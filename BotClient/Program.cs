using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace BotClient
{
    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  코어 디펜스 봇 클라이언트 (콘솔)
    ///
    ///  배틀아레나 TestClient 자리에 둔 테스트 도구입니다.
    ///  Unity 없이 서버를 확인하거나, 혼자서 "팀원" 을 채울 때 씁니다.
    ///
    ///    BotClient                 봇 2명 (탱커 · 힐러)
    ///    BotClient 3               봇 3명 (역할 자동)
    ///    BotClient 2 120           봇 2명, 120초 뒤 종료
    ///
    ///  ★ 봇도 진짜 클라이언트와 똑같은 패킷만 보냅니다
    ///      TCP  LOGIN · USE_ITEM · SKILL
    ///      UDP  MOVE|id|seq|dx|dy|fire
    ///    "맞혔다" · "부활시켰다" 같은 결과는 보내지 않습니다. 서버가 판정합니다.
    /// ═══════════════════════════════════════════════
    /// </summary>
    public static class Program
    {
        public const string SERVER_IP = "127.0.0.1";
        public const int    TCP_PORT  = 7777;
        public const int    UDP_PORT  = 7778;

        // 맵 · 코어 (서버 GameLoop 과 같은 값)
        public const int MAP_W = 20;
        public const int MAP_H = 12;

        public static async Task Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            int count   = args.Length > 0 && int.TryParse(args[0], out int c) ? Math.Clamp(c, 1, 4) : 2;
            int seconds = args.Length > 1 && int.TryParse(args[1], out int s) ? s : 0;

            Console.WriteLine($"[봇] {count}명 접속 · {(seconds > 0 ? seconds + "초 뒤 종료" : "Ctrl+C 로 종료")}");

            var cts = new CancellationTokenSource();
            if (seconds > 0) cts.CancelAfter(TimeSpan.FromSeconds(seconds));
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

            var bots  = new List<Task>();
            int[] roles = { 0, 2, 1, 1 };     // 탱커 · 힐러 · 딜러 · 딜러
            for (int i = 0; i < count; i++)
            {
                var bot = new Bot($"봇{i + 1}", count == 2 ? roles[i] : -1, i);
                bots.Add(bot.RunAsync(cts.Token));
                await Task.Delay(300);
            }

            await Task.WhenAll(bots);
            Console.WriteLine("[봇] 끝");
        }
    }

    public class Bot
    {
        private readonly string _nick;
        private readonly int    _wantRole;
        private readonly int    _index;                 // 몇 번째 봇인지 — 봇끼리 서로 다른 적을 노리게
        private readonly Random _rng = new Random();

        private Socket?    _tcp;
        private UdpClient? _udp;
        private int _id;
        private int _seq;

        // ── 서버가 알려준 상태 (UDP 수신 쓰레드가 쓰고 봇 루프가 읽음 → lock) ──
        private readonly object _lock = new object();
        private int  _x, _y, _hp, _item = -1, _skillCd, _ack, _fx, _fy = 1;
        private bool _down;
        private readonly List<(int x, int y)> _enemies    = new();
        private readonly List<(int x, int y)> _downAllies = new();
        private readonly List<(int x, int y)> _liveAllies = new();   // 서 있는 동료 — 못 지나가는 칸
        private readonly List<(int x, int y)> _items      = new();

        // ── 이번 생각에서 쓰는 값 (봇 루프 안에서만) ──
        private int _cx, _cy;                                    // 내 위치
        private readonly HashSet<(int, int)> _blocked = new();   // 못 들어가는 칸 (동료 · 적)
        private List<(int x, int y)> _thinkEnemies = new();

        // ── 막힘 감지 ──
        private int  _lastX = -1, _lastY = -1, _stuck;
        private bool _triedToMove;                   // 지난번에 걸으려고 했나 (제자리 사격은 막힌 게 아님)

        public Bot(string nick, int role, int index)
        {
            _nick     = nick;
            _wantRole = role;
            _index    = index;
        }

        public async Task RunAsync(CancellationToken ct)
        {
            try
            {
                _tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                await _tcp.ConnectAsync(Program.SERVER_IP, Program.TCP_PORT);
                await SendTcpAsync(new { Type = 1, Nickname = _nick, Role = _wantRole });
                _ = TcpLoopAsync();

                // WELCOME 을 기다려 내 번호를 받습니다
                for (int i = 0; i < 50 && _id == 0; i++) await Task.Delay(100);
                if (_id == 0) { Console.WriteLine($"[{_nick}] 환영 패킷을 못 받았습니다"); return; }

                _udp = new UdpClient();
                _udp.Connect(Program.SERVER_IP, Program.UDP_PORT);
                _ = UdpLoopAsync();

                while (!ct.IsCancellationRequested)
                {
                    await ThinkAsync();
                    await Task.Delay(140, CancellationToken.None);     // 클라 MOVE_COOLDOWN 과 같은 박자
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{_nick}] 에러 : {ex.Message}");
            }
            finally
            {
                try { _tcp?.Close(); } catch { }
                _udp?.Dispose();
            }
        }

        // ═══════════════════════════════════════
        // 봇 머리 — 쓰러진 동료 > 가까운 아이템 > 적
        // ═══════════════════════════════════════
        private async Task ThinkAsync()
        {
            int hp, item, skillCd, faceX, faceY; bool down;
            List<(int x, int y)> downAllies, items;
            lock (_lock)
            {
                if (_seq - _ack > 1) return;   // 서버가 내 지난 입력을 아직 안 썼으면 기다림 (내 위치 정보가 낡음)

                _cx = _x; _cy = _y;
                hp = _hp; item = _item; skillCd = _skillCd; down = _down; faceX = _fx; faceY = _fy;
                _thinkEnemies = new(_enemies);
                downAllies    = new(_downAllies);
                items         = new(_items);

                _blocked.Clear();
                foreach (var a in _liveAllies) _blocked.Add(a);
                foreach (var e in _enemies)    _blocked.Add(e);
            }
            int x = _cx, y = _cy;
            var enemies = _thinkEnemies;

            if (down) { SendMove(0, 0, 0); return; }

            // 걸으려 했는데 몇 번 연속 제자리면 → 빈 옆 칸으로 비켜 섬
            _stuck = (_triedToMove && x == _lastX && y == _lastY) ? _stuck + 1 : 0;
            _lastX = x; _lastY = y;
            if (_stuck >= 4)
            {
                _stuck = 0;
                var free = new List<(int, int)>();
                for (int ddx = -1; ddx <= 1; ddx++)
                    for (int ddy = -1; ddy <= 1; ddy++)
                        if ((ddx != 0 || ddy != 0) && Free(x + ddx, y + ddy)) free.Add((ddx, ddy));
                if (free.Count > 0)
                {
                    var (fdx, fdy) = free[_rng.Next(free.Count)];
                    SendMove(fdx, fdy, LineHasEnemy(x + fdx, y + fdy, fdx, fdy) ? 1 : 0);
                    return;
                }
            }

            // 아이템 : 체력이 낮으면 혼자, 아니면 팀에 나눔
            if (item >= 0)
                await SendTcpAsync(new { Type = 5, Share = !(item == 2 && hp <= 3) });

            // 스킬 : 적이 3칸 안에 있으면
            if (skillCd == 0 && enemies.Exists(e => Cheb(e.x, e.y, x, y) <= 3))
                await SendTcpAsync(new { Type = 6 });

            // 1. 쓰러진 동료가 있으면 옆으로 (옆에 도착하면 그 자리에서 싸움)
            if (downAllies.Count > 0)
            {
                var a = Nearest(downAllies, x, y);
                if (Cheb(a.x, a.y, x, y) > 1)
                {
                    MoveToward(a.x, a.y);
                    return;
                }
            }

            // 2. 빈손이면 아이템 — 적이 없으면 어디든, 있으면 3칸 안만
            if (item < 0 && items.Count > 0)
            {
                var it = Nearest(items, x, y);
                if (enemies.Count == 0 || Cheb(it.x, it.y, x, y) <= 3)
                {
                    MoveToward(it.x, it.y);
                    return;
                }
            }

            if (enemies.Count == 0) { SendMove(0, 0, 0); return; }

            // 3. 적 — 봇끼리 같은 적만 쫓으면 한 줄로 붙어 다니므로, 가까운 순서에서 자기 번호만큼 건너뛴 적을 노림
            enemies.Sort((p, q) => Cheb(p.x, p.y, x, y).CompareTo(Cheb(q.x, q.y, x, y)));
            var t  = enemies[Math.Min(_index, enemies.Count - 1)];
            int dx = t.x - x, dy = t.y - y;
            bool aligned = dx == 0 || dy == 0 || Math.Abs(dx) == Math.Abs(dy);

            if (aligned && !CoreBetween(x, y, t.x, t.y))
            {
                // 같은 줄 — 그쪽을 보고 있으면 제자리에서 쏘고, 아니면 그쪽으로 한 걸음(못 가도 방향은 바뀜)
                int fx = Math.Sign(dx), fy = Math.Sign(dy);
                if (faceX == fx && faceY == fy) SendMove(0, 0, 1);
                else                            SendMove(fx, fy, 1);
                return;
            }

            // 줄 맞추기 — 짧은 축을 줄임. 코어가 가리면 옆으로 비켜섬
            int mx, my;
            if (aligned)                       { mx = dx == 0 ? (x <= 9 ? -1 : 1) : 0; my = dx == 0 ? 0 : (y <= 5 ? -1 : 1); }
            else if (Math.Abs(dx) < Math.Abs(dy)) { mx = Math.Sign(dx); my = 0; }
            else                               { mx = 0; my = Math.Sign(dy); }
            Move(mx, my);
        }

        // ═══════════════════════════════════════
        // 걷기 — 코어 · 동료 · 적이 있는 칸은 피해서
        // ═══════════════════════════════════════

        /// <summary>목표 쪽으로 한 걸음 (막히면 돌아감)</summary>
        private void MoveToward(int tx, int ty) => Move(Math.Sign(tx - _cx), Math.Sign(ty - _cy));

        /// <summary>
        /// 가고 싶은 방향으로 한 걸음. 막혀 있으면 비슷한 방향 중 빈 칸으로.
        /// 걸은 방향 줄에 적이 있으면 걸으면서 쏨 (서버는 걷고 나서 걸은 방향으로 쏩니다)
        /// </summary>
        private void Move(int dx, int dy)
        {
            var (mx, my) = Step(dx, dy);
            int fire = (mx != 0 || my != 0) && LineHasEnemy(_cx + mx, _cy + my, mx, my) ? 1 : 0;
            SendMove(mx, my, fire);
        }

        private (int dx, int dy) Step(int dx, int dy)
        {
            var c = new List<(int, int)> { (dx, dy) };
            if (dx != 0 && dy != 0) { c.Add((dx, 0)); c.Add((0, dy)); }
            else if (dx != 0)       { c.Add((dx, 1)); c.Add((dx, -1)); c.Add((0, 1)); c.Add((0, -1)); }
            else if (dy != 0)       { c.Add((1, dy)); c.Add((-1, dy)); c.Add((1, 0)); c.Add((-1, 0)); }

            foreach (var (cdx, cdy) in c)
                if ((cdx != 0 || cdy != 0) && Free(_cx + cdx, _cy + cdy)) return (cdx, cdy);
            return (0, 0);
        }

        private bool Free(int nx, int ny) =>
            nx >= 0 && nx < Program.MAP_W && ny >= 0 && ny < Program.MAP_H &&
            !IsCore(nx, ny) && !_blocked.Contains((nx, ny));

        /// <summary>(x, y) 에서 (fx, fy) 방향 10칸 안에 적이 있나 (코어에 막히면 끝)</summary>
        private bool LineHasEnemy(int x, int y, int fx, int fy)
        {
            for (int i = 1; i <= 10; i++)
            {
                int cx = x + fx * i, cy = y + fy * i;
                if (cx < 0 || cx >= Program.MAP_W || cy < 0 || cy >= Program.MAP_H || IsCore(cx, cy)) return false;
                if (_thinkEnemies.Contains((cx, cy))) return true;
            }
            return false;
        }

        /// <summary>나와 적 사이 직선에 코어가 있나 (총알이 코어에 막힘)</summary>
        private static bool CoreBetween(int x, int y, int tx, int ty)
        {
            int sx = Math.Sign(tx - x), sy = Math.Sign(ty - y);
            for (int cx = x + sx, cy = y + sy; cx != tx || cy != ty; cx += sx, cy += sy)
            {
                if (IsCore(cx, cy)) return true;
                if (cx < 0 || cx >= Program.MAP_W || cy < 0 || cy >= Program.MAP_H) break;
            }
            return false;
        }

        // 코어 (서버 GameLoop.CORE_X · CORE_Y · CORE_SIZE 와 같음)
        private static bool IsCore(int x, int y) => x >= 9 && x <= 10 && y >= 5 && y <= 6;

        private static (int x, int y) Nearest(List<(int x, int y)> list, int x, int y)
        {
            var best = list[0];
            foreach (var p in list) if (Cheb(p.x, p.y, x, y) < Cheb(best.x, best.y, x, y)) best = p;
            return best;
        }

        private static int Cheb(int ax, int ay, int bx, int by) => Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by));

        // ═══════════════════════════════════════
        // UDP
        // ═══════════════════════════════════════
        private void SendMove(int dx, int dy, int fire)
        {
            if (_udp == null) return;
            _triedToMove = dx != 0 || dy != 0;
            _seq++;
            byte[] data = Encoding.UTF8.GetBytes($"MOVE|{_id}|{_seq}|{dx}|{dy}|{fire}");
            try { _udp.Send(data, data.Length); } catch { }
        }

        private async Task UdpLoopAsync()
        {
            while (_udp != null)
            {
                UdpReceiveResult r;
                try { r = await _udp.ReceiveAsync(); } catch { return; }

                string msg = Encoding.UTF8.GetString(r.Buffer);
                string[] parts = msg.Split('|');

                lock (_lock)
                {
                    switch (parts[0])
                    {
                        case "STATE":
                            int.TryParse(parts[1], out _ack);
                            _downAllies.Clear();
                            _liveAllies.Clear();
                            for (int i = 2; i < parts.Length; i++)
                            {
                                string[] f = parts[i].Split(',');
                                if (f.Length < 15) continue;
                                int id = int.Parse(f[0]);
                                int px = int.Parse(f[2]), py = int.Parse(f[3]);
                                bool down = f[7] == "1";
                                if (id == _id)
                                {
                                    _x = px; _y = py; _hp = int.Parse(f[4]); _down = down;
                                    _item = int.Parse(f[8]); _skillCd = int.Parse(f[14]);
                                    _fx = int.Parse(f[12]); _fy = int.Parse(f[13]);
                                }
                                else if (down) _downAllies.Add((px, py));
                                else           _liveAllies.Add((px, py));
                            }
                            break;

                        case "ENEMIES":
                            _enemies.Clear();
                            for (int i = 1; i < parts.Length; i++)
                            {
                                string[] f = parts[i].Split(',');
                                if (f.Length >= 3) _enemies.Add((int.Parse(f[1]), int.Parse(f[2])));
                            }
                            break;

                        case "ITEMS":
                            _items.Clear();
                            for (int i = 1; i < parts.Length; i++)
                            {
                                string[] f = parts[i].Split(',');
                                if (f.Length >= 3) _items.Add((int.Parse(f[1]), int.Parse(f[2])));
                            }
                            break;
                    }
                }
            }
        }

        // ═══════════════════════════════════════
        // TCP — [길이 4바이트][JSON] (3주차 패킷 그대로)
        // ═══════════════════════════════════════
        private async Task SendTcpAsync(object packet)
        {
            if (_tcp == null) return;
            byte[] body = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(packet));
            byte[] head = BitConverter.GetBytes(body.Length);
            try
            {
                await _tcp.SendAsync(head, SocketFlags.None);
                await _tcp.SendAsync(body, SocketFlags.None);
            }
            catch { }
        }

        private async Task TcpLoopAsync()
        {
            var head = new byte[4];
            while (_tcp != null)
            {
                if (!await ReadExactAsync(head, 4)) break;
                int len = BitConverter.ToInt32(head, 0);
                if (len <= 0 || len > 64 * 1024) break;
                var body = new byte[len];
                if (!await ReadExactAsync(body, len)) break;

                string json = Encoding.UTF8.GetString(body);
                dynamic? p = JsonConvert.DeserializeObject(json);
                if (p == null) continue;

                switch ((int)p.Type)
                {
                    case 11:
                        _id = (int)p.PlayerId;
                        Console.WriteLine($"[{_nick}] 접속 — {(string)p.Message} (역할 {(int)p.Role})");
                        break;
                    case 41:
                        Console.WriteLine($"[{_nick}] 게임 끝 : {(string)p.Result} 웨이브 {(int)p.Wave} — {(string)p.Reason} | {(string)p.Board}");
                        break;
                    case 42:
                        if ((bool)p.Cleared) Console.WriteLine($"[{_nick}] 웨이브 {(int)p.Wave} 클리어");
                        break;
                    case 43:
                        Console.WriteLine($"[{_nick}] {(string)p.Message}");
                        break;
                }
            }
            Console.WriteLine($"[{_nick}] 연결 끊김");
        }

        private async Task<bool> ReadExactAsync(byte[] buf, int size)
        {
            int got = 0;
            while (got < size)
            {
                int n;
                try { n = await _tcp!.ReceiveAsync(new ArraySegment<byte>(buf, got, size - got), SocketFlags.None); }
                catch { return false; }
                if (n == 0) return false;
                got += n;
            }
            return true;
        }
    }
}
