using System;
using System.Net.Sockets;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace CoreDefenseServer
{
    /// <summary>
    /// 클라이언트 한 명과의 연결을 담당
    ///
    /// 클라이언트가 접속할 때마다 이 객체가 하나씩 만들어집니다.
    ///
    /// ═══════════════════════════════════════════════
    ///  [기말] 배틀아레나 → 코어 디펜스 에서 바뀐 것
    ///
    ///   · 코인 · 보석 개수 대신 체력 · 역할 · 쓰러짐 · 들고 있는 아이템을 가집니다
    ///   · USE_ITEM · SKILL · CHAT 패킷을 받습니다
    ///
    ///  ★ 이 클래스는 "받아서 넘기기만" 합니다
    ///
    ///    USE_ITEM 을 받았다고 여기서 체력을 올리면 안 됩니다.
    ///    이 함수는 이 사람 전용 수신 루프(다른 쓰레드)에서 돕니다.
    ///    틱 루프가 같은 순간 그 사람의 체력을 깎고 있을 수 있습니다.
    ///
    ///    그래서 GameLoop.Enqueue(...) 로 "부탁" 만 넣고,
    ///    실제 처리는 틱 루프가 자기 차례에 합니다.
    ///    6주차 UdpServer(받기) / GameLoop(판정) 를 나눈 것과 같은 모양입니다.
    /// ═══════════════════════════════════════════════
    /// </summary>
    public class ClientSession
    {
        public int    PlayerId { get; private set; }
        public string Nickname { get; private set; } = "Unknown";

        // ── 위치 (격자) ──
        public int X { get; set; }
        public int Y { get; set; }

        /// <summary>이 플레이어의 UDP 주소 — 첫 MOVE 가 오면 채워짐 (5주차)</summary>
        public System.Net.EndPoint? UdpEndPoint { get; set; }

        /// <summary>받아본 가장 큰 번호 — 중복 · 역순 패킷 거르기 (5주차)</summary>
        public int LastSeq { get; set; }

        /// <summary>걸음에 실제로 쓴 번호 — 클라 예측 맞추기용 영수증 (6주차)</summary>
        public int AckSeq { get; set; }

        /// <summary>다음 걸음이 가능한 틱 — 속도핵 방어 (6주차)</summary>
        public long NextStepTick { get; set; }

        /// <summary>이번 게임 점수 — 서버만 바꿉니다</summary>
        public int Score { get; set; }

        // ── 8주차 : DB ──
        public int DbPlayerId { get; set; }
        public int BestScore  { get; set; }
        public int BestWave   { get; set; }

        // ═══════════════════════════════════════
        // [기말] 협동 슈터 상태 — 전부 틱 루프만 바꿉니다
        // ═══════════════════════════════════════

        /// <summary>역할 (Role.TANK · DEALER · HEALER)</summary>
        public int  Role  { get; set; }

        public int  Hp    { get; set; }
        public int  MaxHp { get; set; }

        /// <summary>쓰러짐 — 동료가 옆에 2초 서 있으면 일어남</summary>
        public bool Down  { get; set; }

        /// <summary>부활 진행 틱 (0 ~ GameLoop.REVIVE_TICKS)</summary>
        public int  ReviveTicks { get; set; }

        /// <summary>바라보는 방향 — 마지막으로 걸은 방향. 총알이 이쪽으로 나갑니다</summary>
        public int  FaceX { get; set; }
        public int  FaceY { get; set; } = 1;

        /// <summary>다음 발사가 가능한 틱 — 연사 속도도 서버가 셉니다</summary>
        public long NextFireTick  { get; set; }
        public long NextSkillTick { get; set; }

        /// <summary>보호막 · 멀티샷이 끝나는 틱</summary>
        public long ShieldUntil { get; set; }
        public long MultiUntil  { get; set; }

        /// <summary>들고 있는 파워업 (PowerUp.NONE = 빈손) — 한 칸만 들 수 있습니다</summary>
        public int  Item { get; set; } = PowerUp.NONE;

        // ── 이번 게임 기록 (DB · 판 로그) ──
        public int Kills   { get; set; }
        public int Revives { get; set; }
        public int Shared  { get; set; }

        /// <summary>게임 화면에 들어와 있나 (첫 UDP 가 와야 true)</summary>
        public bool InGame => UdpEndPoint != null;

        /// <summary>로그인을 마쳤나 — 로그인 전 UDP 는 틱 루프가 버립니다</summary>
        public bool LoggedIn => _loggedIn;

        /// <summary>닉네임 최대 길이 — players.nickname VARCHAR(20) 과 같아야 합니다</summary>
        public const int MAX_NICKNAME = 20;

        /// <summary>채팅 최대 길이</summary>
        private const int MAX_CHAT = 80;

        private readonly Socket _socket;
        private bool _isConnected = true;
        private bool _loggedIn;

        public ClientSession(Socket socket, int playerId)
        {
            _socket  = socket;
            PlayerId = playerId;
        }

        // ═══════════════════════════════════════
        // 수신 루프
        // ═══════════════════════════════════════
        public async Task RunAsync()
        {
            Console.WriteLine($"[접속] ID:{PlayerId}  {_socket.RemoteEndPoint}");

            try
            {
                while (_isConnected)
                {
                    string? json = await PacketHelper.ReceiveAsync(_socket);
                    if (json == null) break;

                    await HandlePacketAsync(json);
                }
            }
            catch (SocketException se) when (se.SocketErrorCode == SocketError.ConnectionReset ||
                                             se.SocketErrorCode == SocketError.ConnectionAborted)
            {
                // 클라이언트 창을 그냥 닫거나 프로그램이 꺼진 경우 — 에러가 아니라 평범한 퇴장입니다
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[에러] ID:{PlayerId}  {ex.Message}");
            }
            finally
            {
                Disconnect();
            }
        }

        // ═══════════════════════════════════════
        // 패킷 처리
        // ═══════════════════════════════════════
        private async Task HandlePacketAsync(string json)
        {
            dynamic? packet = JsonConvert.DeserializeObject(json);
            if (packet == null) return;

            int type = (int)packet.Type;

            // 로그인 전에는 로그인만 받습니다
            if (!_loggedIn && type != PacketType.LOGIN)
                return;

            switch (type)
            {
                case PacketType.LOGIN:
                    if (_loggedIn) return;           // 두 번 로그인 막기
                    Console.WriteLine($"[수신] ID:{PlayerId}  {json}");
                    await HandleLoginAsync(json);
                    break;

                case PacketType.USE_ITEM:
                {
                    // ★ 여기서 아이템 효과를 주지 않습니다 — 틱 루프에 부탁만
                    UseItemPacket? use = JsonConvert.DeserializeObject<UseItemPacket>(json);
                    GameServer.Instance.Loop.Enqueue(new GameAction
                    {
                        Kind = GameActionKind.UseItem, Session = this, Share = use?.Share ?? false,
                    });
                    break;
                }

                case PacketType.SKILL:
                    GameServer.Instance.Loop.Enqueue(new GameAction
                    {
                        Kind = GameActionKind.Skill, Session = this,
                    });
                    break;

                case PacketType.CHAT:
                {
                    // 팀 채팅 — 협동 게임이라 말이 통해야 합니다
                    ChatPacket? chat = JsonConvert.DeserializeObject<ChatPacket>(json);
                    string msg = (chat?.Message ?? "").Trim();
                    if (msg.Length == 0) return;
                    if (msg.Length > MAX_CHAT) msg = msg.Substring(0, MAX_CHAT);

                    GameServer.Instance.Broadcast(new ChatEchoPacket { Nickname = Nickname, Message = msg });
                    break;
                }

                default:
                    Console.WriteLine($"[경고] 모르는 패킷 타입: {type}");
                    break;
            }
        }

        /// <summary>
        /// 로그인 처리 (8 ~ 10주차 흐름 그대로 + 역할)
        ///
        ///   DB 를 await 로 기다려도 됩니다.
        ///   이 사람 전용 수신 루프라서 기다리는 동안 멈추는 건 이 사람의 로그인뿐입니다.
        /// </summary>
        private async Task HandleLoginAsync(string json)
        {
            LoginPacket? login = JsonConvert.DeserializeObject<LoginPacket>(json);
            if (login == null) return;

            // ── 1. 닉네임 검사 — DB 에 보내기 전에 ──
            string nick = (login.Nickname ?? "").Trim();
            if (nick.Length == 0)           nick = $"Player{PlayerId}";
            if (nick.Length > MAX_NICKNAME) nick = nick.Substring(0, MAX_NICKNAME);

            Nickname = nick;
            string greeting;

            // ── 2. DB 에서 찾거나 만들기 ──
            if (Db.IsAvailable)
            {
                try
                {
                    PlayerRecord player = await PlayerRepository.LoginAsync(nick);

                    // 같은 계정 중복 접속 막기 (8주차)
                    if (!GameServer.Instance.TryClaimAccount(player.Id, PlayerId))
                    {
                        Console.WriteLine($"[로그인] 거부 — {player.Nickname} 은(는) 이미 접속 중");
                        await SendAsync(new NoticePacket
                        {
                            Type    = PacketType.PLAYER_OUT,
                            Message = $"{player.Nickname} 계정은 이미 접속 중입니다."
                        });
                        Disconnect();
                        return;
                    }

                    DbPlayerId = player.Id;
                    Nickname   = player.Nickname;
                    BestScore  = player.BestScore;
                    BestWave   = player.BestWave;

                    greeting = player.GamesPlayed == 0
                        ? $"{Nickname}님, 처음 오셨네요! 코어를 지켜 주세요."
                        : $"{Nickname}님, 다시 오셨네요! 최고 {player.BestScore}점 · 최고 웨이브 {player.BestWave} · {player.GamesPlayed}판";

                    greeting += await RankTextAsync(Nickname);          // 9주차 Redis
                    greeting += await LastMatchTextAsync(Nickname);     // 10주차 MongoDB
                }
                catch (Exception ex)
                {
                    // DB 가 죽어 있어도 게임은 됩니다. 저장만 안 됩니다.
                    Console.WriteLine($"[DB] 로그인 실패 — 손님으로 입장 : {ex.Message}");
                    DbPlayerId = 0;
                    greeting   = $"{Nickname}님, 환영합니다. (DB 연결 실패 — 이번 게임은 저장되지 않습니다)";
                }
            }
            else
            {
                greeting = $"{Nickname}님, 환영합니다. (DB 없이 실행 중 — 저장되지 않습니다)";
            }

            // ── 3. [기말] 역할 정하기 ──
            //   원하는 역할이 있으면 그것, 없으면 지금 가장 적은 역할
            Role  = GameServer.Instance.PickRole(login.Role, PlayerId);
            MaxHp = GameLoop.MaxHpOf(Role);
            Hp    = MaxHp;

            _loggedIn = true;
            Console.WriteLine($"[로그인] {Nickname} · {CoreDefenseServer.Role.Name(Role)} (접속번호 {PlayerId} · DB id {DbPlayerId})");

            // 본인에게 환영 메시지
            await SendAsync(new WelcomePacket
            {
                PlayerId  = PlayerId,
                Message   = greeting,
                Nickname  = Nickname,
                BestScore = BestScore,
                BestWave  = BestWave,
                Role      = Role,
            });

            // 틱 루프에 "들어왔다" 알리기 — 자리 잡기 · 재접속 복구는 틱 루프가 합니다
            GameServer.Instance.Loop.Enqueue(new GameAction { Kind = GameActionKind.Join, Session = this });

            // 다른 사람들에게 입장 알림
            GameServer.Instance.Broadcast(new NoticePacket
            {
                Type    = PacketType.PLAYER_IN,
                Message = $"{Nickname}님({CoreDefenseServer.Role.Name(Role)})이 입장했습니다."
            }, exceptPlayerId: PlayerId);
        }

        /// <summary>[9주차] 인사말 뒤 전체 순위 — Redis 가 없으면 빈 문자열</summary>
        private static async Task<string> RankTextAsync(string nickname)
        {
            if (!RedisCache.IsAvailable) return "";

            try
            {
                int? rank = await RankingCache.RankOfAsync(nickname);
                return rank == null ? "" : $" · 전체 {rank}위";
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>[10주차] 인사말 뒤 지난 게임 기록 — MongoDB 가 없으면 빈 문자열</summary>
        private static async Task<string> LastMatchTextAsync(string nickname)
        {
            if (!MongoStore.IsAvailable) return "";

            try
            {
                var recent = await MatchLogRepository.RecentByNicknameAsync(nickname, 1);
                if (recent.Count == 0) return "";

                LogPlayer? me = recent[0].Players.Find(p => p.Nickname == nickname);
                return me == null ? ""
                    : $" · 지난 게임 웨이브 {recent[0].WaveReached} ({me.Score}점 · {me.Kills}처치)";
            }
            catch (Exception)
            {
                return "";
            }
        }

        // ═══════════════════════════════════════
        // 전송
        // ═══════════════════════════════════════
        public async Task SendAsync(object packet)
        {
            if (!_isConnected) return;

            try
            {
                await PacketHelper.SendAsync(_socket, packet);
            }
            catch
            {
                Disconnect();
            }
        }

        // ═══════════════════════════════════════
        // 연결 종료
        // ═══════════════════════════════════════
        public void Disconnect()
        {
            if (!_isConnected) return;
            _isConnected = false;

            Console.WriteLine($"[퇴장] {Nickname} (ID:{PlayerId})");

            try
            {
                _socket.Shutdown(SocketShutdown.Both);
                _socket.Close();
            }
            catch { }

            // [기말] 틱 루프에 "나갔다" 알리기 — 게임 중이면 기록을 보관해 둡니다 (재접속 복구)
            if (_loggedIn)
                GameServer.Instance.Loop.Enqueue(new GameAction { Kind = GameActionKind.Leave, Session = this });

            GameServer.Instance.RemoveSession(PlayerId);
            if (DbPlayerId != 0)
                GameServer.Instance.ReleaseAccount(DbPlayerId, PlayerId);

            GameServer.Instance.Broadcast(new NoticePacket
            {
                Type    = PacketType.PLAYER_OUT,
                Message = $"{Nickname}님이 나갔습니다."
            });
        }
    }
}
