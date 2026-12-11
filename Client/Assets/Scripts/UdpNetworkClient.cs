using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace CoreDefense
{
    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  UDP 담당 (배틀아레나 v5 의 UdpNetworkClient 를 키운 것)
    ///
    ///  보내기 : MOVE|플레이어ID|시퀀스|DX|DY|FIRE
    ///           ★ 좌표도, 총알 방향도 안 보냅니다. "가고 싶다 · 쏘고 싶다" 만.
    ///
    ///  받기   : STATE   플레이어 전원 (+ 내 AckSeq)
    ///           ENEMIES 적
    ///           BULLETS 총알
    ///           ITEMS   바닥의 파워업
    ///           WORLD   코어 체력 · 웨이브 · 단계
    ///
    ///  ★ 종류마다 "가장 최근 것" 만 씁니다
    ///    UDP 는 순서가 섞이고 가끔 빠집니다. 그래도 매 틱 새로 오니
    ///    밀린 것은 버리고 마지막 것만 그리면 됩니다. (5주차)
    ///
    ///  ★ 수신은 다른 쓰레드라서 큐에 넣기만 하고,
    ///    GameManager.Update(메인 쓰레드)가 꺼내서 그립니다. (Unity 는 메인 쓰레드에서만 그림)
    /// ═══════════════════════════════════════════════
    /// </summary>
    public class UdpNetworkClient
    {
        private const string SERVER_IP   = "127.0.0.1";
        private const int    SERVER_PORT = 7778;

        private Socket     _socket;
        private IPEndPoint _serverEndPoint;
        private bool       _isRunning;
        private int        _playerId;
        private int        _seq;

        private readonly ConcurrentQueue<string> _stateQueue  = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<string> _enemyQueue  = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<string> _bulletQueue = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<string> _itemQueue   = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<string> _worldQueue  = new ConcurrentQueue<string>();

        public bool IsRunning => _isRunning;

        public void Start(int playerId)
        {
            _playerId = playerId;

            try
            {
                _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                _socket.Bind(new IPEndPoint(IPAddress.Any, 0));
                IgnoreServerDownError();

                _serverEndPoint = new IPEndPoint(IPAddress.Parse(SERVER_IP), SERVER_PORT);
                _isRunning = true;

                _ = ReceiveLoopAsync();
                Debug.Log($"[UDP] 시작 (PlayerId {playerId})");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UDP] 시작 실패 : {ex.Message}");
                _isRunning = false;
            }
        }

        /// <summary>Windows : 서버가 꺼져 있을 때 오는 ICMP 를 무시 (5주차)</summary>
        private void IgnoreServerDownError()
        {
            if (_socket == null) return;
            try
            {
                const int SIO_UDP_CONNRESET = -1744830452;
                _socket.IOControl((IOControlCode)SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
            }
            catch { }   // Mac · Linux 에는 없는 옵션
        }

        /// <summary>입력 하나 보내고 번호를 돌려줌 (예측 · 보정에 씀)</summary>
        public int SendInput(int dx, int dy, bool fire)
        {
            if (!_isRunning || _socket == null) return 0;

            _seq++;
            SendRawAsync($"MOVE|{_playerId}|{_seq}|{dx}|{dy}|{(fire ? 1 : 0)}");
            return _seq;
        }

        private async void SendRawAsync(string msg)
        {
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(msg);
                await _socket.SendToAsync(new ArraySegment<byte>(data), SocketFlags.None, _serverEndPoint);
            }
            catch { }   // UDP 는 실패해도 다음에 또 보냅니다
        }

        private async Task ReceiveLoopAsync()
        {
            byte[]   buffer = new byte[8192];
            EndPoint from   = new IPEndPoint(IPAddress.Any, 0);

            while (_isRunning)
            {
                try
                {
                    var result = await _socket.ReceiveFromAsync(new ArraySegment<byte>(buffer), SocketFlags.None, from);
                    string msg = Encoding.UTF8.GetString(buffer, 0, result.ReceivedBytes);

                    if      (msg.StartsWith("STATE"))   _stateQueue.Enqueue(msg);
                    else if (msg.StartsWith("ENEMIES")) _enemyQueue.Enqueue(msg);
                    else if (msg.StartsWith("BULLETS")) _bulletQueue.Enqueue(msg);
                    else if (msg.StartsWith("ITEMS"))   _itemQueue.Enqueue(msg);
                    else if (msg.StartsWith("WORLD"))   _worldQueue.Enqueue(msg);
                }
                catch (SocketException se) when (se.SocketErrorCode == SocketError.ConnectionReset)
                {
                    continue;
                }
                catch (Exception ex)
                {
                    if (_isRunning) Debug.LogWarning($"[UDP] 수신 중단 : {ex.Message}");
                    break;
                }
            }
        }

        private static string Latest(ConcurrentQueue<string> q)
        {
            string latest = null;
            while (q.TryDequeue(out string msg)) latest = msg;
            return latest;
        }

        // ═══════════════════════════════════════
        // 꺼내기 — 새 것이 없으면 false (화면은 그대로 둠)
        // ═══════════════════════════════════════

        /// <summary>STATE|152|1,홍길동,…|3,철수,…</summary>
        public bool TryGetLatestState(out List<PlayerState> players, out int ackSeq)
        {
            players = null;
            ackSeq  = 0;

            string latest = Latest(_stateQueue);
            if (latest == null) return false;

            string[] parts = latest.Split('|');
            if (parts.Length >= 2) int.TryParse(parts[1], out ackSeq);

            players = new List<PlayerState>();
            for (int i = 2; i < parts.Length; i++)
                if (PlayerState.TryParse(parts[i].Split(','), out PlayerState p))
                    players.Add(p);

            return true;
        }

        public bool TryGetLatestEnemies(out List<EnemyState> enemies)
        {
            enemies = null;
            string latest = Latest(_enemyQueue);
            if (latest == null) return false;

            enemies = new List<EnemyState>();
            foreach (string[] f in Rows(latest))
            {
                if (f.Length < 6) continue;
                var e = new EnemyState();
                if (!int.TryParse(f[0], out e.Id)) continue;
                int.TryParse(f[1], out e.X);
                int.TryParse(f[2], out e.Y);
                int.TryParse(f[3], out e.Type);
                int.TryParse(f[4], out e.Hp);
                int.TryParse(f[5], out e.MaxHp);
                e.Type = Mathf.Clamp(e.Type, 0, 2);
                if (e.MaxHp <= 0) e.MaxHp = 1;
                enemies.Add(e);
            }
            return true;
        }

        public bool TryGetLatestBullets(out List<Vector2Int> bullets)
        {
            bullets = null;
            string latest = Latest(_bulletQueue);
            if (latest == null) return false;

            bullets = new List<Vector2Int>();
            foreach (string[] f in Rows(latest))
            {
                if (f.Length < 2) continue;
                if (int.TryParse(f[0], out int x) && int.TryParse(f[1], out int y))
                    bullets.Add(new Vector2Int(x, y));
            }
            return true;
        }

        public bool TryGetLatestItems(out List<ItemState> items)
        {
            items = null;
            string latest = Latest(_itemQueue);
            if (latest == null) return false;

            items = new List<ItemState>();
            foreach (string[] f in Rows(latest))
            {
                if (f.Length < 4) continue;
                var it = new ItemState();
                if (!int.TryParse(f[0], out it.ItemId)) continue;
                int.TryParse(f[1], out it.X);
                int.TryParse(f[2], out it.Y);
                int.TryParse(f[3], out it.Type);
                it.Type = Mathf.Clamp(it.Type, 0, 2);
                items.Add(it);
            }
            return true;
        }

        /// <summary>WORLD|코어hp|코어maxHp|웨이브|단계|남은적|남은초</summary>
        public bool TryGetLatestWorld(out WorldState world)
        {
            world = null;
            string latest = Latest(_worldQueue);
            if (latest == null) return false;

            string[] p = latest.Split('|');
            if (p.Length < 7) return false;

            world = new WorldState();
            int.TryParse(p[1], out world.CoreHp);
            int.TryParse(p[2], out world.CoreMaxHp);
            int.TryParse(p[3], out world.Wave);
            int.TryParse(p[4], out world.Phase);
            int.TryParse(p[5], out world.EnemiesLeft);
            int.TryParse(p[6], out world.RemainSec);
            if (world.CoreMaxHp <= 0) world.CoreMaxHp = 1;
            return true;
        }

        /// <summary>ENEMIES|7,3,9,0,2,2|8,15,2,1,1,1  → 첫 칸(종류 이름)을 건너뛰고 행마다 쉼표로 나눔</summary>
        private static IEnumerable<string[]> Rows(string packet, int skip = 1)
        {
            string[] parts = packet.Split('|');
            for (int i = skip; i < parts.Length; i++)
                yield return parts[i].Split(',');
        }

        public void Stop()
        {
            _isRunning = false;
            try { _socket?.Close(); } catch { }
            _socket = null;
            Debug.Log("[UDP] 종료");
        }
    }
}
