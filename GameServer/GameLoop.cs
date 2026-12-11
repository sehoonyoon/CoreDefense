using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace CoreDefenseServer
{
    // ═══════════════════════════════════════════════════
    //  게임 안의 물건들 — 전부 틱 루프 안에서만 만들고 고칩니다
    // ═══════════════════════════════════════════════════

    /// <summary>맵에 떨어진 파워업 하나</summary>
    public class Item
    {
        public int Id;
        public int X;
        public int Y;
        public int Type;   // PowerUp.MULTISHOT · SHIELD · HEAL
    }

    /// <summary>적 종류 — 클라이언트의 enum EnemyType 과 같은 번호</summary>
    public static class EnemyKind
    {
        public const int GRUNT  = 0;   // 보통   체력 2 · 보통 속도 (0.6초에 한 칸)
        public const int RUNNER = 1;   // 돌격   체력 1 · 빠름
        public const int BRUTE  = 2;   // 거구   체력 7 · 느림 · 아프게 때림 · 아이템을 꼭 떨굼

        public static string Name(int k) => k switch { GRUNT => "보통", RUNNER => "돌격", BRUTE => "거구", _ => "?" };
    }

    public class Enemy
    {
        public int  Id;
        public int  Type;
        public int  X;
        public int  Y;
        public int  Hp;
        public int  MaxHp;
        public int  StepTicks;      // 몇 틱마다 한 칸
        public int  Damage;
        public int  Points;
        public long NextStepTick;
        public long NextAttackTick;

        /// <summary>
        /// 이 적을 때린 사람들 (접속 번호)
        ///
        /// 협동 콤보 판정에 씁니다. 두 명 이상이 때린 적이 죽으면 "같이 잡았다".
        /// HashSet 이라 같은 사람이 열 번 때려도 한 명으로 셉니다.
        /// </summary>
        public HashSet<int> Attackers = new HashSet<int>();
    }

    public class Bullet
    {
        public int  X;
        public int  Y;
        public int  Dx;
        public int  Dy;
        public int  OwnerId;        // 쏜 사람 (접속 번호)
        public int  Damage;
        public int  StepsLeft;      // 사거리
        public long NextStepTick;
    }

    /// <summary>
    /// [기말] 다른 쓰레드(TCP 수신 루프)가 틱 루프에 맡기는 일
    ///
    /// 아이템 사용 · 스킬 · 입장 · 퇴장은 TCP 로 오는데,
    /// TCP 수신 루프는 사람마다 따로 도는 다른 쓰레드입니다.
    /// 거기서 체력을 바로 바꾸면 틱 루프와 같은 값을 동시에 건드리게 됩니다.
    ///
    /// 그래서 UDP 입력과 똑같이 "큐에 넣고, 틱이 꺼내 쓴다" 로 통일했습니다.
    /// 틱 루프가 혼자 처리하니 lock 이 필요 없습니다. (6주차 GameLoop 주석의 원칙)
    /// </summary>
    public enum GameActionKind { Join, Leave, UseItem, Skill }

    public class GameAction
    {
        public GameActionKind Kind;
        public ClientSession  Session = null!;
        public bool           Share;
    }

    /// <summary>
    /// [기말] 재접속 복구용 보관함
    ///
    /// 게임 중에 끊긴 사람의 기록을 DB id 로 보관합니다.
    /// 같은 게임 안에 다시 들어오면 점수 · 처치 수를 돌려줍니다.
    /// 끝내 안 돌아오면 이 기록으로 DB 에 저장합니다. (나갔다고 기록이 사라지면 안 되니까)
    /// </summary>
    public class StashedPlayer
    {
        public int    DbId;
        public string Nickname = "";
        public int    Role;
        public int    Score;
        public int    Kills;
        public int    Revives;
        public int    Shared;
    }

    /// <summary>게임 단계</summary>
    public enum Phase
    {
        Waiting   = 0,   // 아무도 없음
        Countdown = 1,   // 곧 시작
        Playing   = 2,   // 웨이브 진행 중
        WaveBreak = 3,   // 웨이브 사이 쉬는 시간
        Result    = 4,   // 결과 화면
    }

    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  [기말] 코어 디펜스 게임 루프
    ///
    ///  배틀아레나 GameLoop 의 뼈대를 그대로 씁니다.
    ///
    ///    6주차   틱 루프 · 사람별 입력 줄 · 걸음 쿨타임 · AckSeq       → 그대로
    ///    8주차   판은 서버가 시작하고 끝냄 · 저장 큐                   → 그대로
    ///    10주차  판 안의 사건을 모아 MongoDB 로                       → 사건 종류만 바뀜
    ///
    ///  바뀐 것은 "틱 안의 게임 규칙" 입니다.
    ///
    ///    배틀아레나   아이템 스폰 → 줍기 판정 → 점수
    ///    코어 디펜스  적 스폰 → 적 이동 · 공격 → 총알 이동 · 명중 판정
    ///                 → 쓰러짐 · 부활 → 파워업 줍기 → 웨이브 · 승패
    ///
    ///  ★ 판정은 전부 서버가 합니다 (서버 권위)
    ///
    ///    클라이언트가 보내는 것    "이쪽으로 가고 싶다" · "쏘고 싶다" · "아이템 쓰고 싶다"
    ///    서버가 정하는 것          위치 · 총알 방향 · 연사 속도 · 명중 · 체력 · 점수 · 승패
    ///
    ///    클라가 "맞혔다" 고 보내는 패킷은 아예 없습니다.
    ///    그래서 명중 조작 · 무적 · 연사핵이 들어올 자리가 없습니다.
    ///
    ///  ── 틱 하나에서 일어나는 일 ──
    ///
    ///      0. 부탁    입장 · 퇴장 · 아이템 · 스킬 (TCP 에서 온 것)
    ///      1. 단계    대기 → 카운트다운 → 게임 → 결과
    ///      2. 받기    MOVE 를 검사해서 사람별 줄에 세움              (6주차 그대로)
    ///      3. 걸음    줄에서 하나 꺼내 이동 + 사격 요청 처리          (6주차 + 사격)
    ///      4. 게임    웨이브 · 총알 · 적 · 부활 · 줍기 · 승패
    ///      5. 알리기  STATE · ENEMIES · BULLETS · ITEMS · WORLD
    /// ═══════════════════════════════════════════════
    /// </summary>
    public class GameLoop
    {
        // ── 맵 ──
        public const int MAP_W = 20;
        public const int MAP_H = 12;

        /// <summary>코어 — 맵 가운데 2x2 칸 (9~10, 5~6)</summary>
        public const int CORE_X = 9;
        public const int CORE_Y = 5;
        public const int CORE_SIZE = 2;
        public const int CORE_MAX_HP = 80;

        /// <summary>틱 간격 (33ms ≒ 초당 30번)</summary>
        private const int TICK_MS = 33;

        /// <summary>
        /// [기말] 정확한 틱 간격 (1000 / 30 = 33.33ms)
        ///
        ///   배틀아레나는 매 틱 Task.Delay(33) 를 했습니다.
        ///   Delay 는 "최소 33ms" 라서 실제로는 34~36ms 씩 걸리고, 그 오차가 쌓입니다.
        ///   맥에서 재 보니 초당 29틱 → 한 걸음(4틱)이 138ms.
        ///   클라는 132ms 마다 보내니 서버가 조금씩 못 따라가서 입력 줄이 차고,
        ///   게임을 오래 할수록 조작이 밀렸습니다 (줄 상한 5개 = 최대 0.7초 지연).
        ///
        ///   그래서 "몇 ms 쉬기" 가 아니라 "다음 틱 시각까지 쉬기" 로 바꿨습니다.
        ///   한 틱이 늦으면 다음 틱이 그만큼 덜 쉬어서 평균이 정확히 30틱이 됩니다.
        /// </summary>
        private const double TICK_INTERVAL_MS = 1000.0 / 30;
        private const int TICKS_PER_SEC = 30;

        // ── 6주차 그대로 : 입력 버퍼 상한 · 걸음 쿨타임 (클라 MOVE_COOLDOWN 과 같아야 함) ──
        private const int MAX_PENDING = 5;
        private const int STEP_TICKS  = 4;

        // ── 웨이브 ──
        public  const int MAX_WAVE          = 10;
        private const int COUNTDOWN_SECONDS = 5;
        private const int WAVE_BREAK_SECONDS = 4;
        public  const int BREAK_SECONDS     = 8;    // 결과 화면
        private const int MAX_ENEMIES       = 30;

        // ── 전투 ──
        private const int BULLET_STEP_TICKS  = 2;    // 총알은 2틱에 한 칸 (초당 15칸)
        private const int BULLET_RANGE       = 10;
        private const int ENEMY_ATTACK_TICKS = 30;   // 적은 1초에 한 번 때림
        private const int AGGRO_RANGE        = 4;    // 이 거리 안의 플레이어를 노림, 아니면 코어

        // ── 협동 ──
        public  const int REVIVE_TICKS    = 60;      // 옆에 2초 서 있으면 부활
        private const int COMBO_BONUS     = 5;       // 같이 잡으면 때린 사람 전원 +5
        private const int REVIVE_POINTS   = 20;
        private const int SHARE_POINTS    = 10;
        private const int WAVE_CLEAR_POINTS = 20;

        // ── 파워업 ──
        private const int MAX_ITEMS         = 6;
        private const int ITEM_SPAWN_TICKS  = 300;   // 10초마다 하나 (맵에 3개 미만일 때)
        private const int DROP_PERCENT      = 20;    // 보통 적이 떨굴 확률

        //   (나만 쓸 때)                 (팀에 나눌 때 — 한 사람 몫은 절반)
        private const int SELF_MULTI_TICKS  = 300;   private const int SHARE_MULTI_TICKS  = 150;
        private const int SELF_SHIELD_TICKS = 150;   private const int SHARE_SHIELD_TICKS = 75;
        private const int SELF_HEAL         = 6;     private const int SHARE_HEAL         = 3;

        // ═══════════════════════════════════════
        // 역할별 능력치 — 기획서 "캐릭터별 역할 분화"
        //
        //            체력   연사(틱)  공격력   스킬
        //   탱커      12      12        2     방벽 : 나 + 주변 2칸 동료 보호막 3초   (12초)
        //   딜러       6       6        1     난사 : 8방향 동시 발사                (8초)
        //   힐러       8      10        1     치유 : 주변 3칸 +3 회복 · 2칸 안 쓰러진 동료 즉시 부활 (10초)
        // ═══════════════════════════════════════
        public static int MaxHpOf(int role)     => role switch { Role.TANK => 12, Role.DEALER => 6,  _ => 8  };
        private static int FireTicksOf(int role) => role switch { Role.TANK => 12, Role.DEALER => 6,  _ => 10 };
        private static int DamageOf(int role)    => role switch { Role.TANK => 2,  _ => 1 };
        private static int SkillTicksOf(int role) => role switch { Role.TANK => 360, Role.DEALER => 240, _ => 300 };

        /// <summary>시연용 스위치 (6주차 그대로) — --nodefense</summary>
        public static bool DefenseOff = false;

        private readonly UdpServer _udp;
        private readonly SaveQueue _saveQueue;
        private readonly Random    _rng = new Random();

        // ── 틱 루프 안에서만 건드리므로 일반 컬렉션으로 충분합니다 ──
        private readonly List<Enemy>  _enemies = new List<Enemy>();
        private readonly List<Bullet> _bullets = new List<Bullet>();
        private readonly Dictionary<int, Item> _items = new Dictionary<int, Item>();
        private readonly Dictionary<int, Queue<InputCommand>> _pending = new Dictionary<int, Queue<InputCommand>>();
        private readonly Dictionary<int, StashedPlayer> _stash = new Dictionary<int, StashedPlayer>();
        private int _nextItemId;
        private int _nextEnemyId;

        /// <summary>다른 쓰레드가 넣고 틱 루프가 꺼내는 부탁 줄</summary>
        private readonly ConcurrentQueue<GameAction> _actions = new ConcurrentQueue<GameAction>();

        // ── 게임 상태 ──
        private Phase    _phase = Phase.Waiting;
        private DateTime _phaseEndsAt;
        private int      _roundNo;
        private DateTime _roundStartedAt;
        private int      _coreHp = CORE_MAX_HP;
        private int      _wave;
        private int      _waveTotal;
        private int      _waveSpawned;
        private long     _nextSpawnTick;
        private bool     _scoreDirty;

        // 이번 틱에 게임이 끝났나 (적 반복문 도중에 끝내지 않으려고 표시만 해 둠)
        private bool     _endRequested;
        private bool     _endClear;
        private string   _endReason = "";

        // [10주차] 이번 게임에 일어난 일 (판 로그 → MongoDB)
        private List<RoundEvent> _events = new List<RoundEvent>();

        // ── 통계 ──
        private long _tick;
        private long _inputCount;
        private long _rejectCount;
        private long _dropCount;

        public long  Tick        => _tick;
        public long  InputCount  => _inputCount;
        public long  RejectCount => _rejectCount;
        public long  DropCount   => _dropCount;
        public int   RoundNo     => _roundNo;
        public int   Wave        => _wave;
        public int   CoreHp      => _coreHp;
        public int   EnemyCount  => _enemies.Count;
        public Phase CurrentPhase => _phase;
        public bool  InRound     => _phase == Phase.Playing || _phase == Phase.WaveBreak;

        public GameLoop(UdpServer udp, SaveQueue saveQueue)
        {
            _udp       = udp;
            _saveQueue = saveQueue;
        }

        /// <summary>다른 쓰레드에서 부르는 유일한 입구</summary>
        public void Enqueue(GameAction action) => _actions.Enqueue(action);

        // ═══════════════════════════════════════
        // 루프
        // ═══════════════════════════════════════
        public async Task RunAsync()
        {
            Console.WriteLine($"[게임] 틱 루프 시작 ({1000 / TICK_MS}fps · 맵 {MAP_W}x{MAP_H} · 코어 체력 {CORE_MAX_HP})");
            Console.WriteLine($"[게임] 입력 버퍼 {MAX_PENDING}개 · 걸음 쿨타임 {STEP_TICKS}틱({STEP_TICKS * TICK_MS}ms)");
            Console.WriteLine($"[게임] 웨이브 {MAX_WAVE}개를 막으면 클리어 · 코어 파괴 또는 전원 쓰러지면 실패");
            Console.WriteLine();

            var clock = System.Diagnostics.Stopwatch.StartNew();
            double nextTickAt = 0;

            while (true)
            {
                nextTickAt += TICK_INTERVAL_MS;
                double wait = nextTickAt - clock.Elapsed.TotalMilliseconds;
                if (wait > 1) await Task.Delay((int)wait);

                // 너무 밀렸으면(0.2초 이상 — 맥이 잠들었다 깬 경우 등) 따라잡지 말고 지금부터 다시
                if (clock.Elapsed.TotalMilliseconds - nextTickAt > 200)
                    nextTickAt = clock.Elapsed.TotalMilliseconds;

                _tick++;

                try
                {
                    var all = GameServer.Instance.GetSessions();

                    // 0. 부탁 처리 (입장 · 퇴장 · 아이템 · 스킬)
                    ProcessActions(all);

                    var players = all.FindAll(s => s.LoggedIn && s.InGame);

                    // 1. 단계 진행
                    UpdatePhase(players);

                    // 2 · 3. 입력 → 걸음 · 사격
                    IntakeInputs();
                    StepPlayers(all);

                    // 4. 게임 규칙 — 게임 중일 때만
                    if (InRound)
                    {
                        if (_phase == Phase.Playing) UpdateWave(players);
                        StepBullets();
                        StepEnemies(players);
                        UpdateRevives(players);
                        CheckPickups(players);
                        if (_tick % ITEM_SPAWN_TICKS == 0 && _items.Count < 3) SpawnRandomItem();
                        CheckDefeat(players);

                        if (_endRequested) EndRound(all);
                    }

                    if (_scoreDirty)
                    {
                        _scoreDirty = false;
                        BroadcastScore(all);
                    }

                    // 5. 알리기
                    await BroadcastAsync(players);
                }
                catch (Exception ex)
                {
                    // ★ 틱 하나가 실패해도 루프는 살아 있어야 합니다
                    //   (예외가 새면 RunAsync 가 끝나고 게임 전체가 조용히 멈춥니다)
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[게임] 틱 {_tick} 에러 : {ex}");
                    Console.ResetColor();
                }
            }
        }

        // ═══════════════════════════════════════
        // 0. 부탁 처리
        // ═══════════════════════════════════════
        private void ProcessActions(List<ClientSession> all)
        {
            while (_actions.TryDequeue(out GameAction? a))
            {
                switch (a.Kind)
                {
                    case GameActionKind.Join:    OnJoin(a.Session, all); break;
                    case GameActionKind.Leave:   OnLeave(a.Session);     break;
                    case GameActionKind.UseItem: UseItem(a.Session, a.Share, all); break;
                    case GameActionKind.Skill:   UseSkill(a.Session, all); break;
                }
            }
        }

        /// <summary>
        /// 입장 — 자리 잡기 + 재접속이면 기록 돌려주기
        ///
        /// 기획서의 "다시 접속했다" 흐름
        ///   사용자 재인증          → 로그인 (DB 닉네임)
        ///   기존 세션 확인         → _stash 에 그 DB id 가 있나
        ///   복귀 가능하면 복구      → 같은 게임 안이면 점수 · 처치 수를 돌려줌
        ///   복귀 불가면 로비로      → 게임이 이미 끝났으면 새 사람처럼 대기
        /// </summary>
        private void OnJoin(ClientSession s, List<ClientSession> all)
        {
            PlaceAtSpawn(s, all);
            s.Hp = s.MaxHp;

            if (InRound && s.DbPlayerId != 0 && _stash.TryGetValue(s.DbPlayerId, out StashedPlayer? old))
            {
                _stash.Remove(s.DbPlayerId);
                s.Score   = old.Score;
                s.Kills   = old.Kills;
                s.Revives = old.Revives;
                s.Shared  = old.Shared;

                Console.WriteLine($"[복귀] {s.Nickname} — {_roundNo}번째 게임에 다시 합류 ({s.Score}점 복구)");
                AddEvent("rejoin", s.Nickname, score: s.Score);
                Notify("rejoin", $"{s.Nickname} 복귀! (점수 {s.Score} 복구)");
                _scoreDirty = true;
            }

            SendPhaseInfo(s);
        }

        /// <summary>퇴장 — 게임 중이면 기록을 보관 (재접속 복구 · DB 저장용)</summary>
        private void OnLeave(ClientSession s)
        {
            _pending.Remove(s.PlayerId);

            if (!InRound || s.DbPlayerId == 0) return;
            if (s.Score == 0 && s.Kills == 0 && s.Revives == 0) return;   // 한 것이 없으면 보관할 것도 없음

            _stash[s.DbPlayerId] = new StashedPlayer
            {
                DbId = s.DbPlayerId, Nickname = s.Nickname, Role = s.Role,
                Score = s.Score, Kills = s.Kills, Revives = s.Revives, Shared = s.Shared,
            };
            AddEvent("leave", s.Nickname, score: s.Score);
            Console.WriteLine($"[보관] {s.Nickname} 의 기록을 보관합니다 ({s.Score}점) — 이번 게임 안에 돌아오면 복구");
        }

        /// <summary>막 들어온 사람에게 지금 상황을 알려 줌</summary>
        private void SendPhaseInfo(ClientSession s)
        {
            switch (_phase)
            {
                case Phase.Countdown:
                    _ = s.SendAsync(new LobbyPacket { Seconds = RemainSeconds, Message = "곧 시작합니다" });
                    break;

                case Phase.Playing:
                case Phase.WaveBreak:
                    _ = s.SendAsync(new RoundStartPacket { RoundNo = _roundNo });
                    _ = s.SendAsync(new WavePacket { Wave = _wave, Total = _waveTotal, MaxWave = MAX_WAVE });
                    break;

                default:
                    _ = s.SendAsync(new LobbyPacket { Seconds = 0, Message = "다음 게임을 기다리는 중" });
                    break;
            }
        }

        // ═══════════════════════════════════════
        // 1. 단계 — 대기 → 카운트다운 → 게임(웨이브 ↔ 휴식) → 결과 → 대기
        // ═══════════════════════════════════════
        private void UpdatePhase(List<ClientSession> players)
        {
            switch (_phase)
            {
                case Phase.Waiting:
                    if (players.Count > 0)
                    {
                        _phase       = Phase.Countdown;
                        _phaseEndsAt = DateTime.Now.AddSeconds(COUNTDOWN_SECONDS);
                        GameServer.Instance.Broadcast(new LobbyPacket
                        {
                            Seconds = COUNTDOWN_SECONDS,
                            Message = $"{COUNTDOWN_SECONDS}초 뒤 시작 — 같이 할 사람은 지금 들어오세요",
                        });
                        Console.WriteLine($"[게임] {COUNTDOWN_SECONDS}초 뒤 시작");
                    }
                    break;

                case Phase.Countdown:
                    if (players.Count == 0) { _phase = Phase.Waiting; break; }
                    if (DateTime.Now >= _phaseEndsAt) StartRound();
                    break;

                case Phase.WaveBreak:
                    if (DateTime.Now >= _phaseEndsAt) StartWave(_wave + 1, players.Count);
                    break;

                case Phase.Result:
                    if (DateTime.Now >= _phaseEndsAt) _phase = Phase.Waiting;
                    break;
            }
        }

        private void StartRound()
        {
            _roundNo++;
            _roundStartedAt = DateTime.Now;
            _coreHp         = CORE_MAX_HP;
            _enemies.Clear();
            _bullets.Clear();
            _items.Clear();
            _stash.Clear();
            _events         = new List<RoundEvent>();
            _endRequested   = false;

            var all = GameServer.Instance.GetSessions();
            foreach (var s in all)
            {
                if (!s.LoggedIn) continue;
                ResetForRound(s);
                PlaceAtSpawn(s, all);
            }

            int count = all.FindAll(s => s.LoggedIn && s.InGame).Count;
            Console.WriteLine($"[게임] {_roundNo}번째 게임 시작 — {count}명");

            GameServer.Instance.Broadcast(new RoundStartPacket { RoundNo = _roundNo });
            StartWave(1, count);
            _scoreDirty = true;
        }

        private static void ResetForRound(ClientSession s)
        {
            s.Score   = 0;
            s.Kills   = 0;
            s.Revives = 0;
            s.Shared  = 0;
            s.Hp      = s.MaxHp;
            s.Down    = false;
            s.ReviveTicks   = 0;
            s.Item          = PowerUp.NONE;
            s.ShieldUntil   = 0;
            s.MultiUntil    = 0;
            s.NextSkillTick = 0;
        }

        /// <summary>
        /// 웨이브 시작
        ///
        /// 적 수 = 4 + 웨이브 x 2 + (인원 - 1) x 2
        ///   혼자 해도, 넷이 해도 할 만하도록 인원에 따라 늘립니다.
        /// </summary>
        private void StartWave(int wave, int playerCount)
        {
            _wave          = wave;
            _waveTotal     = 4 + wave * 2 + Math.Max(0, playerCount - 1) * 2;
            _waveSpawned   = 0;
            _nextSpawnTick = _tick + TICKS_PER_SEC;    // 1초 뒤 첫 적
            _phase         = Phase.Playing;

            Console.WriteLine($"[웨이브] {wave}/{MAX_WAVE} 시작 — 적 {_waveTotal}마리");
            AddEvent("wave", "", wave: wave);

            GameServer.Instance.Broadcast(new WavePacket { Wave = wave, Total = _waveTotal, MaxWave = MAX_WAVE });
        }

        // ═══════════════════════════════════════
        // 2. 받기 — 6주차 그대로 (검사해서 줄에 세우기만)
        // ═══════════════════════════════════════
        private void IntakeInputs()
        {
            while (_udp.Inputs.TryDequeue(out InputCommand cmd))
            {
                _inputCount++;

                // 검사 1 : 로그인한 사람인가
                ClientSession? s = GameServer.Instance.FindSession(cmd.PlayerId);
                if (s == null || !s.LoggedIn) { _rejectCount++; continue; }

                // 검사 2 : 정말 그 사람이 보낸 건가 (첫 주소로 고정)
                if (s.UdpEndPoint == null)
                {
                    s.UdpEndPoint = cmd.From;
                    Console.WriteLine($"[UDP] {s.Nickname} 주소 등록 : {cmd.From}");
                }
                else if (!Equals(s.UdpEndPoint, cmd.From)) { _rejectCount++; continue; }

                // 검사 3 : 지난 번호인가
                if (cmd.Seq <= s.LastSeq) { _rejectCount++; continue; }
                s.LastSeq = cmd.Seq;

                // 검사 4 : 한 걸음인가 · 사격 값이 0/1 인가
                if (Math.Abs(cmd.Dx) > 1 || Math.Abs(cmd.Dy) > 1 || cmd.Fire < 0 || cmd.Fire > 1)
                {
                    _rejectCount++;
                    continue;
                }

                if (!_pending.TryGetValue(cmd.PlayerId, out Queue<InputCommand>? q))
                {
                    q = new Queue<InputCommand>();
                    _pending[cmd.PlayerId] = q;
                }

                // 줄이 꽉 찼으면 가장 오래된 것을 버림 (6주차 — 최신 의도가 더 중요)
                if (!DefenseOff && q.Count >= MAX_PENDING)
                {
                    q.Dequeue();
                    _dropCount++;
                }

                q.Enqueue(cmd);
            }
        }

        // ═══════════════════════════════════════
        // 3. 걸음 + 사격
        //
        //   걸음은 6주차와 같습니다. 쿨타임이 끝났을 때 줄에서 하나만 꺼냅니다.
        //   ★ 그 입력에 FIRE=1 이 있으면 "쏘고 싶다" 로 받아서
        //     연사 쿨타임(역할별)이 끝났을 때만 서버가 총알을 만듭니다.
        //
        //     → 사격 패킷을 초당 300개 보내도 딜러는 0.2초에 한 발입니다.
        //       속도핵을 걸음 쿨타임으로 막은 것과 같은 방법입니다.
        // ═══════════════════════════════════════
        private void StepPlayers(List<ClientSession> all)
        {
            foreach (var s in all)
            {
                if (!DefenseOff && _tick < s.NextStepTick) continue;
                if (!_pending.TryGetValue(s.PlayerId, out Queue<InputCommand>? q)) continue;
                if (q.Count == 0) continue;

                InputCommand cmd = q.Dequeue();
                s.NextStepTick = _tick + STEP_TICKS;

                // ★ 쓰러져 있어도 영수증(AckSeq)은 올려 줍니다
                //   안 올리면 클라는 그 입력을 "아직 처리 안 됨" 으로 계속 들고 있게 됩니다.
                s.AckSeq = cmd.Seq;
                if (s.Down) continue;

                if (cmd.Dx != 0 || cmd.Dy != 0)
                {
                    s.FaceX = cmd.Dx;
                    s.FaceY = cmd.Dy;

                    int nx = Math.Clamp(s.X + cmd.Dx, 0, MAP_W - 1);
                    int ny = Math.Clamp(s.Y + cmd.Dy, 0, MAP_H - 1);

                    // 코어 칸은 못 들어갑니다 (클라 StepGrid 도 같은 규칙 — 예측이 맞으려면)
                    // 적이 있는 칸도 못 들어갑니다 (몸으로 막기). 클라는 적 위치를 확실히 모르니
                    // 여기서는 예측이 틀릴 수 있고, 다음 STATE 의 AckSeq 로 바로 맞춰집니다 (6주차 보정).
                    // [기말] 살아 있는 동료가 서 있는 칸도 못 들어갑니다 (겹쳐서 하나처럼 보이는 것 방지)
                    if (!IsCore(nx, ny) && EnemyAt(nx, ny) == null && !AllyAt(all, s, nx, ny))
                    {
                        s.X = nx;
                        s.Y = ny;
                    }
                }

                if (cmd.Fire == 1 && InRound && _tick >= s.NextFireTick)
                {
                    s.NextFireTick = _tick + FireTicksOf(s.Role);
                    Fire(s);
                }
            }

            // 나간 사람의 줄 치우기
            if (_pending.Count > all.Count)
            {
                var live = new HashSet<int>();
                foreach (var s in all) live.Add(s.PlayerId);
                var gone = new List<int>();
                foreach (int id in _pending.Keys) if (!live.Contains(id)) gone.Add(id);
                foreach (int id in gone) _pending.Remove(id);
            }
        }

        // 8방향 (시계 방향) — 멀티샷 · 난사에 씁니다
        private static readonly int[] DIR_X = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] DIR_Y = { 1, 1, 0, -1, -1, -1, 0, 1 };

        private static int DirIndex(int dx, int dy)
        {
            for (int i = 0; i < 8; i++)
                if (DIR_X[i] == dx && DIR_Y[i] == dy) return i;
            return 0;
        }

        /// <summary>바라보는 쪽으로 발사 — 멀티샷이면 양옆 45도로 두 발 더</summary>
        private void Fire(ClientSession s)
        {
            int d = DirIndex(s.FaceX, s.FaceY);
            AddBullet(s, DIR_X[d], DIR_Y[d]);

            if (s.MultiUntil > _tick)
            {
                int l = (d + 7) % 8, r = (d + 1) % 8;
                AddBullet(s, DIR_X[l], DIR_Y[l]);
                AddBullet(s, DIR_X[r], DIR_Y[r]);
            }
        }

        private void AddBullet(ClientSession s, int dx, int dy)
        {
            // 적과 같은 칸에서 쏘면 (적이 막 걸어 들어온 경우) 그 자리에서 바로 맞습니다
            Enemy? pointBlank = EnemyAt(s.X, s.Y);
            if (pointBlank != null)
            {
                HitEnemy(pointBlank, s.PlayerId, DamageOf(s.Role));
                return;
            }

            _bullets.Add(new Bullet
            {
                X = s.X, Y = s.Y, Dx = dx, Dy = dy,
                OwnerId      = s.PlayerId,
                Damage       = DamageOf(s.Role),
                StepsLeft    = BULLET_RANGE,
                NextStepTick = _tick,          // 이번 틱에 바로 한 칸 — 바로 앞의 적도 맞습니다
            });
        }

        // ═══════════════════════════════════════
        // 4-1. 웨이브 — 적 내보내기 · 클리어 판정
        // ═══════════════════════════════════════
        private void UpdateWave(List<ClientSession> players)
        {
            if (_waveSpawned < _waveTotal && _tick >= _nextSpawnTick && _enemies.Count < MAX_ENEMIES)
            {
                SpawnEnemy();
                _waveSpawned++;
                _nextSpawnTick = _tick + Math.Max(18, 54 - _wave * 3);   // 웨이브가 오를수록 촘촘하게
            }

            if (_waveSpawned >= _waveTotal && _enemies.Count == 0)
                WaveCleared(players);
        }

        private void WaveCleared(List<ClientSession> players)
        {
            Console.WriteLine($"[웨이브] {_wave}/{MAX_WAVE} 클리어 — 코어 {_coreHp}/{CORE_MAX_HP}");
            AddEvent("wave_clear", "", wave: _wave);

            if (_wave >= MAX_WAVE)
            {
                RequestEnd(true, $"웨이브 {MAX_WAVE}까지 모두 막았습니다!");
                return;
            }

            // 보상 : 살아 있는 사람 +20점 · 체력 +2 · 쓰러진 동료는 절반 체력으로 일어남
            foreach (var s in players)
            {
                if (s.Down)
                {
                    s.Down        = false;
                    s.Hp          = Math.Max(1, s.MaxHp / 2);
                    s.ReviveTicks = 0;
                }
                else
                {
                    s.Score += WAVE_CLEAR_POINTS;
                    s.Hp     = Math.Min(s.MaxHp, s.Hp + 2);
                }
            }
            _bullets.Clear();
            _scoreDirty = true;

            _phase       = Phase.WaveBreak;
            _phaseEndsAt = DateTime.Now.AddSeconds(WAVE_BREAK_SECONDS);

            GameServer.Instance.Broadcast(new WavePacket
            {
                Wave = _wave, Total = _waveTotal, Cleared = true, BreakSec = WAVE_BREAK_SECONDS, MaxWave = MAX_WAVE,
            });
        }

        /// <summary>
        /// 적 하나 만들기 — 맵 가장자리에서
        ///
        ///   웨이브 1   보통만
        ///   웨이브 2~  돌격 섞임
        ///   웨이브 3~  거구 섞임 (웨이브가 오를수록 많이)
        ///   3웨이브마다 체력 +1
        /// </summary>
        private void SpawnEnemy()
        {
            int roll = _rng.Next(100);
            int type = EnemyKind.GRUNT;
            if (_wave >= 3 && roll < 8 + _wave * 2)  type = EnemyKind.BRUTE;
            else if (_wave >= 2 && roll < 45)        type = EnemyKind.RUNNER;

            int bonusHp = (_wave - 1) / 3;

            var e = new Enemy { Id = ++_nextEnemyId, Type = type };
            switch (type)
            {
                case EnemyKind.RUNNER: e.MaxHp = 1 + bonusHp; e.StepTicks = 8;  e.Damage = 1; e.Points = 15; break;
                case EnemyKind.BRUTE:  e.MaxHp = 7 + bonusHp; e.StepTicks = 24; e.Damage = 3; e.Points = 30; break;
                default:               e.MaxHp = 2 + bonusHp; e.StepTicks = 18; e.Damage = 1; e.Points = 10; break;
            }
            e.Hp           = e.MaxHp;
            e.NextStepTick = _tick + e.StepTicks;

            // 가장자리 빈칸 찾기 (10번 시도)
            for (int tries = 0; tries < 10; tries++)
            {
                int x, y;
                switch (_rng.Next(4))
                {
                    case 0:  x = 0;              y = _rng.Next(MAP_H); break;
                    case 1:  x = MAP_W - 1;      y = _rng.Next(MAP_H); break;
                    case 2:  x = _rng.Next(MAP_W); y = 0;              break;
                    default: x = _rng.Next(MAP_W); y = MAP_H - 1;      break;
                }
                if (EnemyAt(x, y) != null) continue;

                e.X = x;
                e.Y = y;
                _enemies.Add(e);
                return;
            }

            // 자리가 없으면 다음 기회에 (spawned 는 이미 올랐으니 웨이브 수를 맞추기 위해 하나 덜 냄)
        }

        // ═══════════════════════════════════════
        // 4-2. 총알 — 한 칸씩 움직이며 명중 판정
        //
        //   ★ 명중은 서버만 판정합니다
        //     클라이언트 화면의 총알은 서버가 보낸 위치를 그리는 것뿐입니다.
        // ═══════════════════════════════════════
        private void StepBullets()
        {
            for (int i = _bullets.Count - 1; i >= 0; i--)
            {
                Bullet b = _bullets[i];
                if (_tick < b.NextStepTick) continue;

                b.NextStepTick = _tick + BULLET_STEP_TICKS;
                b.X += b.Dx;
                b.Y += b.Dy;
                b.StepsLeft--;

                // 맵 밖 · 코어에 막힘 · 사거리 끝
                if (b.X < 0 || b.X >= MAP_W || b.Y < 0 || b.Y >= MAP_H || IsCore(b.X, b.Y) || b.StepsLeft < 0)
                {
                    _bullets.RemoveAt(i);
                    continue;
                }

                Enemy? hit = EnemyAt(b.X, b.Y);
                if (hit == null) continue;

                _bullets.RemoveAt(i);
                HitEnemy(hit, b.OwnerId, b.Damage);
            }
        }

        private void HitEnemy(Enemy e, int ownerId, int damage)
        {
            e.Attackers.Add(ownerId);
            e.Hp -= damage;
            if (e.Hp > 0) return;

            _enemies.Remove(e);

            ClientSession? killer = GameServer.Instance.FindSession(ownerId);
            string killerName = killer?.Nickname ?? "?";
            if (killer != null)
            {
                killer.Score += e.Points;
                killer.Kills++;
            }

            // ── 협동 콤보 — 두 명 이상이 때린 적 ──
            bool combo = e.Attackers.Count >= 2;
            if (combo)
            {
                var names = new List<string>();
                foreach (int id in e.Attackers)
                {
                    ClientSession? a = GameServer.Instance.FindSession(id);
                    if (a == null) continue;
                    a.Score += COMBO_BONUS;
                    names.Add(a.Nickname);
                }
                string who = string.Join("+", names);
                AddEvent("combo", who, x: e.X, y: e.Y, points: COMBO_BONUS, enemy: EnemyKind.Name(e.Type));
                Notify("combo", $"협동 콤보! {who} 각 +{COMBO_BONUS}");
            }
            else
            {
                AddEvent("kill", killerName, x: e.X, y: e.Y, points: e.Points, enemy: EnemyKind.Name(e.Type));
            }

            // ── 아이템 드롭 — 거구 · 협동 콤보는 반드시, 나머지는 20% ──
            if (e.Type == EnemyKind.BRUTE || combo || _rng.Next(100) < DROP_PERCENT)
                DropItem(e.X, e.Y);

            _scoreDirty = true;
        }

        // ═══════════════════════════════════════
        // 4-3. 적 — 가까운 플레이어를 쫓거나 코어로 감
        // ═══════════════════════════════════════
        private void StepEnemies(List<ClientSession> players)
        {
            foreach (Enemy e in _enemies.ToArray())
            {
                if (_endRequested) return;

                // ── 옆에 플레이어가 있으면 때림 ──
                ClientSession? adjacent = null;
                foreach (var p in players)
                {
                    if (p.Down) continue;
                    if (Cheb(e.X, e.Y, p.X, p.Y) <= 1) { adjacent = p; break; }
                }

                if (adjacent != null)
                {
                    if (_tick >= e.NextAttackTick)
                    {
                        e.NextAttackTick = _tick + ENEMY_ATTACK_TICKS;
                        DamagePlayer(adjacent, e.Damage, e);
                    }
                    continue;
                }

                // ── 코어 옆이면 코어를 때림 ──
                if (CoreDistance(e.X, e.Y) <= 1)
                {
                    if (_tick >= e.NextAttackTick)
                    {
                        e.NextAttackTick = _tick + ENEMY_ATTACK_TICKS;
                        DamageCore(e.Damage);
                    }
                    continue;
                }

                // ── 이동 ──
                if (_tick < e.NextStepTick) continue;
                e.NextStepTick = _tick + e.StepTicks;

                // 목표 : AGGRO_RANGE 안의 가장 가까운 플레이어, 없으면 코어
                int tx = CORE_X, ty = CORE_Y, best = int.MaxValue;
                foreach (var p in players)
                {
                    if (p.Down) continue;
                    int d = Cheb(e.X, e.Y, p.X, p.Y);
                    if (d <= AGGRO_RANGE && d < best) { best = d; tx = p.X; ty = p.Y; }
                }
                if (best == int.MaxValue)
                {
                    // 코어의 가장 가까운 칸으로
                    tx = Math.Clamp(e.X, CORE_X, CORE_X + CORE_SIZE - 1);
                    ty = Math.Clamp(e.Y, CORE_Y, CORE_Y + CORE_SIZE - 1);
                }

                int dx = Math.Sign(tx - e.X);
                int dy = Math.Sign(ty - e.Y);

                // 대각선 → 가로만 → 세로만 순서로 시도 (막히면 비켜 가기)
                if (!TryMoveEnemy(e, dx, dy, players) &&
                    !(dx != 0 && TryMoveEnemy(e, dx, 0, players)))
                {
                    if (dy != 0) TryMoveEnemy(e, 0, dy, players);
                }
            }
        }

        private bool TryMoveEnemy(Enemy e, int dx, int dy, List<ClientSession> players)
        {
            if (dx == 0 && dy == 0) return false;

            int nx = e.X + dx, ny = e.Y + dy;
            if (nx < 0 || nx >= MAP_W || ny < 0 || ny >= MAP_H) return false;
            if (IsCore(nx, ny)) return false;
            if (EnemyAt(nx, ny) != null) return false;
            foreach (var p in players)
                if (!p.Down && p.X == nx && p.Y == ny) return false;   // 플레이어가 몸으로 막음 (탱커!)

            e.X = nx;
            e.Y = ny;
            return true;
        }

        private void DamagePlayer(ClientSession p, int damage, Enemy from)
        {
            if (p.Down) return;
            if (p.ShieldUntil > _tick) return;      // 보호막이 막음

            p.Hp -= damage;
            if (p.Hp > 0) return;

            p.Hp          = 0;
            p.Down        = true;
            p.ReviveTicks = 0;
            p.MultiUntil  = 0;

            Console.WriteLine($"[쓰러짐] {p.Nickname} ({EnemyKind.Name(from.Type)}에게)");
            AddEvent("down", p.Nickname, x: p.X, y: p.Y, enemy: EnemyKind.Name(from.Type));
            Notify("down", $"{p.Nickname} 쓰러짐! 옆에 2초 서면 부활");
        }

        private void DamageCore(int damage)
        {
            int before = _coreHp;
            _coreHp = Math.Max(0, _coreHp - damage);

            // 절반 · 4분의 1 을 넘을 때만 알림 (매번 보내면 알림창이 넘칩니다)
            int half = CORE_MAX_HP / 2, quarter = CORE_MAX_HP / 4;
            if (before > half && _coreHp <= half)       Notify("core", $"코어 체력 절반! ({_coreHp}/{CORE_MAX_HP})");
            if (before > quarter && _coreHp <= quarter) Notify("core", $"코어 위험! ({_coreHp}/{CORE_MAX_HP})");

            if (_coreHp <= 0)
            {
                AddEvent("core_destroyed", "", wave: _wave);
                RequestEnd(false, "코어가 파괴되었습니다");
            }
        }

        // ═══════════════════════════════════════
        // 4-4. 부활 — 쓰러진 동료 옆(1칸)에 2초 서 있기
        //
        //   한 명이라도 옆에 있으면 진행, 아무도 없으면 처음부터.
        //   적을 막으면서 동료도 구해야 하는 기획서의 "동료 부활"
        // ═══════════════════════════════════════
        private void UpdateRevives(List<ClientSession> players)
        {
            foreach (var d in players)
            {
                if (!d.Down) continue;

                ClientSession? helper = null;
                foreach (var h in players)
                {
                    if (h == d || h.Down) continue;
                    if (Cheb(d.X, d.Y, h.X, h.Y) <= 1) { helper = h; break; }
                }

                if (helper == null)
                {
                    d.ReviveTicks = 0;
                    continue;
                }

                d.ReviveTicks++;
                if (d.ReviveTicks < REVIVE_TICKS) continue;

                Revive(d, helper);
            }
        }

        private void Revive(ClientSession d, ClientSession helper)
        {
            d.Down        = false;
            d.Hp          = Math.Max(1, d.MaxHp / 2);
            d.ReviveTicks = 0;

            helper.Score += REVIVE_POINTS;
            helper.Revives++;
            _scoreDirty = true;

            Console.WriteLine($"[부활] {helper.Nickname} → {d.Nickname}");
            AddEvent("revive", helper.Nickname, target: d.Nickname, points: REVIVE_POINTS);
            Notify("revive", $"{helper.Nickname} 이(가) {d.Nickname} 을(를) 일으켰습니다! +{REVIVE_POINTS}");
        }

        // ═══════════════════════════════════════
        // 4-5. 파워업 — 떨어뜨리기 · 줍기 (배틀아레나 아이템 판정 그대로)
        // ═══════════════════════════════════════
        private void DropItem(int x, int y)
        {
            if (_items.Count >= MAX_ITEMS) return;
            int id = ++_nextItemId;
            _items[id] = new Item { Id = id, X = x, Y = y, Type = _rng.Next(3) };
        }

        private void SpawnRandomItem()
        {
            for (int tries = 0; tries < 10; tries++)
            {
                int x = _rng.Next(MAP_W), y = _rng.Next(MAP_H);
                if (IsCore(x, y)) continue;
                DropItem(x, y);
                return;
            }
        }

        private void CheckPickups(List<ClientSession> players)
        {
            if (_items.Count == 0) return;

            foreach (var s in players)
            {
                // 쓰러졌거나 이미 들고 있으면 못 주움 (한 칸만)
                if (s.Down || s.Item != PowerUp.NONE) continue;

                foreach (var item in _items.Values)
                {
                    if (item.X != s.X || item.Y != s.Y) continue;

                    // ★ 틱 루프가 혼자 돌아서 "먼저 찾은 사람" 이 확정됩니다 (6주차와 같은 이유)
                    _items.Remove(item.Id);
                    s.Item = item.Type;

                    AddEvent("pickup", s.Nickname, item: PowerUp.Key(item.Type), x: item.X, y: item.Y);
                    GameServer.Instance.Broadcast(new TakenPacket
                    {
                        ItemId = item.Id, PlayerId = s.PlayerId, Nickname = s.Nickname, ItemType = item.Type,
                    });
                    break;
                }
            }
        }

        /// <summary>
        /// 아이템 쓰기 — 기획서의 "자원 공유"
        ///
        ///   나만    효과가 큼          (멀티샷 10초 · 보호막 5초 · 회복 +6)
        ///   팀 전체 한 사람 몫은 절반   (멀티샷 5초 · 보호막 2.5초 · 회복 +3) + 나눈 사람 +10점
        ///
        ///   혼자 강해질지, 팀 전체 생존에 쓸지 고르는 것이 전략입니다.
        /// </summary>
        private void UseItem(ClientSession s, bool share, List<ClientSession> all)
        {
            if (!InRound || s.Down || s.Item == PowerUp.NONE) return;

            int type = s.Item;
            s.Item = PowerUp.NONE;

            if (!share)
            {
                ApplyPowerUp(s, type, false);
                AddEvent("use", s.Nickname, item: PowerUp.Key(type));
                return;
            }

            int n = 0;
            foreach (var t in all)
            {
                if (!t.LoggedIn || !t.InGame || t.Down) continue;
                ApplyPowerUp(t, type, true);
                n++;
            }

            s.Shared++;
            s.Score += SHARE_POINTS;
            _scoreDirty = true;

            AddEvent("share", s.Nickname, item: PowerUp.Key(type), points: n);
            Notify("share", $"{s.Nickname} 이(가) {PowerUp.Name(type)}을(를) 팀 {n}명에게 나눴습니다!");
        }

        private void ApplyPowerUp(ClientSession t, int type, bool shared)
        {
            switch (type)
            {
                case PowerUp.MULTISHOT:
                    t.MultiUntil = Math.Max(t.MultiUntil, _tick + (shared ? SHARE_MULTI_TICKS : SELF_MULTI_TICKS));
                    break;
                case PowerUp.SHIELD:
                    t.ShieldUntil = Math.Max(t.ShieldUntil, _tick + (shared ? SHARE_SHIELD_TICKS : SELF_SHIELD_TICKS));
                    break;
                case PowerUp.HEAL:
                    t.Hp = Math.Min(t.MaxHp, t.Hp + (shared ? SHARE_HEAL : SELF_HEAL));
                    break;
            }
        }

        /// <summary>역할 스킬 — 쿨타임도 서버가 셉니다</summary>
        private void UseSkill(ClientSession s, List<ClientSession> all)
        {
            if (!InRound || s.Down || _tick < s.NextSkillTick) return;
            s.NextSkillTick = _tick + SkillTicksOf(s.Role);

            switch (s.Role)
            {
                case Role.TANK:
                {
                    // 방벽 : 나 + 주변 2칸 동료 3초 보호막
                    int n = 0;
                    foreach (var t in all)
                    {
                        if (!t.LoggedIn || !t.InGame || t.Down) continue;
                        if (Cheb(s.X, s.Y, t.X, t.Y) > 2) continue;
                        t.ShieldUntil = Math.Max(t.ShieldUntil, _tick + 90);
                        n++;
                    }
                    AddEvent("skill", s.Nickname, item: "guard", points: n);
                    Notify("skill", $"{s.Nickname} 방벽! 주변 {n}명 보호막");
                    break;
                }

                case Role.DEALER:
                    // 난사 : 8방향 동시 발사
                    for (int i = 0; i < 8; i++) AddBullet(s, DIR_X[i], DIR_Y[i]);
                    AddEvent("skill", s.Nickname, item: "burst");
                    Notify("skill", $"{s.Nickname} 난사!");
                    break;

                default:
                {
                    // 치유 : 주변 3칸 +3 회복 · 2칸 안 쓰러진 동료 즉시 부활
                    int healed = 0;
                    foreach (var t in all)
                    {
                        if (!t.LoggedIn || !t.InGame) continue;
                        int d = Cheb(s.X, s.Y, t.X, t.Y);

                        if (t.Down && d <= 2 && t != s)
                        {
                            Revive(t, s);
                        }
                        else if (!t.Down && d <= 3)
                        {
                            t.Hp = Math.Min(t.MaxHp, t.Hp + 3);
                            healed++;
                        }
                    }
                    AddEvent("skill", s.Nickname, item: "heal", points: healed);
                    Notify("skill", $"{s.Nickname} 치유! {healed}명 회복");
                    break;
                }
            }
        }

        // ═══════════════════════════════════════
        // 4-6. 승패
        // ═══════════════════════════════════════
        private void CheckDefeat(List<ClientSession> players)
        {
            if (_endRequested) return;

            if (players.Count == 0)
            {
                RequestEnd(false, "모두 나갔습니다");
                return;
            }

            foreach (var p in players)
                if (!p.Down) return;

            AddEvent("wipe", "", wave: _wave);
            RequestEnd(false, "전원 쓰러졌습니다");
        }

        private void RequestEnd(bool clear, string reason)
        {
            if (_endRequested) return;
            _endRequested = true;
            _endClear     = clear;
            _endReason    = reason;
        }

        /// <summary>
        /// 게임 끝 — 순위를 매겨 알리고, DB 저장을 "맡긴다" (8주차 그대로)
        ///
        ///   ★ await MatchRepository.SaveAsync(...) 를 여기서 부르지 않습니다
        ///     틱 안에서 기다리면 저장이 끝날 때까지 게임 전체가 멈춥니다.
        /// </summary>
        private void EndRound(List<ClientSession> all)
        {
            _endRequested = false;
            _phase        = Phase.Result;
            _phaseEndsAt  = DateTime.Now.AddSeconds(BREAK_SECONDS);
            _enemies.Clear();
            _bullets.Clear();
            _items.Clear();

            int waveReached = _wave;
            string result = _endClear ? "CLEAR" : "FAIL";

            // ── 참가자 : 지금 있는 사람 + 중간에 나간 사람(보관함) ──
            var rows = new List<(int dbId, string nick, int role, int score, int kills, int revives, int shared)>();
            var seen = new HashSet<int>();
            foreach (var s in all)
            {
                if (!s.LoggedIn || !s.InGame) continue;
                rows.Add((s.DbPlayerId, s.Nickname, s.Role, s.Score, s.Kills, s.Revives, s.Shared));
                if (s.DbPlayerId != 0) seen.Add(s.DbPlayerId);
            }
            foreach (var p in _stash.Values)
            {
                if (seen.Contains(p.DbId)) continue;
                rows.Add((p.DbId, p.Nickname, p.Role, p.Score, p.Kills, p.Revives, p.Shared));
            }
            _stash.Clear();

            rows.Sort((a, b) => b.score.CompareTo(a.score));

            var board = new StringBuilder();
            for (int i = 0; i < rows.Count; i++)
            {
                if (board.Length > 0) board.Append('|');
                board.Append($"{i + 1},{rows[i].nick},{rows[i].score},{rows[i].kills},{rows[i].revives}");
            }

            Console.ForegroundColor = _endClear ? ConsoleColor.Green : ConsoleColor.Yellow;
            Console.WriteLine($"[게임] {_roundNo}번째 게임 {(_endClear ? "클리어" : "실패")} — 웨이브 {waveReached} · {_endReason}");
            Console.ResetColor();

            AddEvent(_endClear ? "clear" : "fail", "", wave: waveReached);

            GameServer.Instance.Broadcast(new RoundEndPacket
            {
                RoundNo   = _roundNo,
                Board     = board.ToString(),
                NextInSec = BREAK_SECONDS,
                Result    = result,
                Wave      = waveReached,
                Reason    = _endReason,
            });

            // ── 저장 큐에 넣기 ──
            var record = new MatchRecord
            {
                RoundNo     = _roundNo,
                StartedAt   = _roundStartedAt,
                EndedAt     = DateTime.Now,
                WaveReached = waveReached,
                Result      = result,
                CoreHp      = _coreHp,
                Events      = _events,
            };

            var saved = new HashSet<int>();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.dbId == 0) continue;               // 손님은 저장하지 않음
                if (!saved.Add(r.dbId)) continue;        // 같은 계정이 두 번이면 한 번만

                record.Entries.Add(new MatchEntry
                {
                    PlayerId = r.dbId, Nickname = r.nick, Role = r.role,
                    Score = r.score, Ranking = i + 1,
                    Kills = r.kills, Revives = r.revives, Shared = r.shared,
                });
            }

            if (record.Entries.Count > 0)
            {
                _saveQueue.Enqueue(record);            // ✓ 넣고 바로 다음 틱으로
                Console.WriteLine($"[게임] {_roundNo}번째 게임 결과를 저장 큐에 넣었습니다 ({record.Entries.Count}명)");
            }
        }

        // ═══════════════════════════════════════
        // 5. 알리기 (UDP)
        //
        //   STATE 는 받는 사람마다 AckSeq 가 달라서 앞머리만 바꿔 붙입니다 (6주차).
        //   나머지(ENEMIES · BULLETS · ITEMS · WORLD)는 모두에게 같습니다.
        // ═══════════════════════════════════════
        private async Task BroadcastAsync(List<ClientSession> players)
        {
            if (players.Count == 0) return;

            var body = new StringBuilder();
            foreach (var s in players)
            {
                int shieldSec = s.ShieldUntil > _tick ? (int)Math.Ceiling((s.ShieldUntil - _tick) / (double)TICKS_PER_SEC) : 0;
                int multiSec  = s.MultiUntil  > _tick ? (int)Math.Ceiling((s.MultiUntil  - _tick) / (double)TICKS_PER_SEC) : 0;
                int skillSec  = s.NextSkillTick > _tick ? (int)Math.Ceiling((s.NextSkillTick - _tick) / (double)TICKS_PER_SEC) : 0;
                int revivePct = s.ReviveTicks * 100 / REVIVE_TICKS;

                body.Append($"|{s.PlayerId},{s.Nickname},{s.X},{s.Y},{s.Hp},{s.MaxHp},{s.Role},{(s.Down ? 1 : 0)}," +
                            $"{s.Item},{shieldSec},{multiSec},{revivePct},{s.FaceX},{s.FaceY},{skillSec}");
            }

            var enemies = new StringBuilder(UdpPacket.ENEMIES);
            foreach (var e in _enemies)
                enemies.Append($"|{e.Id},{e.X},{e.Y},{e.Type},{e.Hp},{e.MaxHp}");

            var bullets = new StringBuilder(UdpPacket.BULLETS);
            foreach (var b in _bullets)
                bullets.Append($"|{b.X},{b.Y}");

            var items = new StringBuilder(UdpPacket.ITEMS);
            foreach (var it in _items.Values)
                items.Append($"|{it.Id},{it.X},{it.Y},{it.Type}");

            int left = InRound ? (_waveTotal - _waveSpawned) + _enemies.Count : 0;
            string world    = $"{UdpPacket.WORLD}|{_coreHp}|{CORE_MAX_HP}|{_wave}|{(int)_phase}|{left}|{RemainSeconds}";
            string bodyMsg  = body.ToString();
            string enemyMsg = enemies.ToString();
            string bulletMsg = bullets.ToString();
            string itemsMsg = items.ToString();

            foreach (var s in players)
            {
                EndPointSend(s, $"{UdpPacket.STATE}|{s.AckSeq}{bodyMsg}");
                EndPointSend(s, enemyMsg);
                EndPointSend(s, bulletMsg);
                EndPointSend(s, itemsMsg);
                EndPointSend(s, world);
            }

            await Task.CompletedTask;
        }

        private void EndPointSend(ClientSession s, string msg)
        {
            if (s.UdpEndPoint == null) return;
            _ = _udp.SendToAsync(s.UdpEndPoint, msg);
        }

        private void BroadcastScore(List<ClientSession> all)
        {
            var sb = new StringBuilder();
            foreach (var s in all)
            {
                if (!s.LoggedIn) continue;
                if (sb.Length > 0) sb.Append('|');
                sb.Append($"{s.PlayerId},{s.Nickname},{s.Score}");
            }
            GameServer.Instance.Broadcast(new ScorePacket { Board = sb.ToString() });
        }

        // ═══════════════════════════════════════
        // 도우미
        // ═══════════════════════════════════════

        /// <summary>남은 초 (카운트다운 · 웨이브 휴식 · 결과 화면)</summary>
        public int RemainSeconds =>
            _phase == Phase.Countdown || _phase == Phase.WaveBreak || _phase == Phase.Result
                ? Math.Max(0, (int)Math.Ceiling((_phaseEndsAt - DateTime.Now).TotalSeconds))
                : 0;

        public static bool IsCore(int x, int y) =>
            x >= CORE_X && x < CORE_X + CORE_SIZE && y >= CORE_Y && y < CORE_Y + CORE_SIZE;

        /// <summary>체비쇼프 거리 — 대각선도 1칸 (8방향 격자)</summary>
        private static int Cheb(int x1, int y1, int x2, int y2) => Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2));

        /// <summary>코어의 가장 가까운 칸까지 거리</summary>
        private static int CoreDistance(int x, int y)
        {
            int cx = Math.Clamp(x, CORE_X, CORE_X + CORE_SIZE - 1);
            int cy = Math.Clamp(y, CORE_Y, CORE_Y + CORE_SIZE - 1);
            return Cheb(x, y, cx, cy);
        }

        /// <summary>그 칸에 서 있는 (쓰러지지 않은) 다른 플레이어가 있나</summary>
        private static bool AllyAt(List<ClientSession> all, ClientSession me, int x, int y)
        {
            foreach (var o in all)
                if (o != me && o.LoggedIn && o.InGame && !o.Down && o.X == x && o.Y == y) return true;
            return false;
        }

        private Enemy? EnemyAt(int x, int y)
        {
            foreach (var e in _enemies)
                if (e.X == x && e.Y == y) return e;
            return null;
        }

        // 코어 주변 출발 자리 8곳
        private static readonly (int x, int y)[] SPAWNS =
        {
            (8, 5), (11, 6), (8, 6), (11, 5), (9, 4), (10, 7), (10, 4), (9, 7),
        };

        private static void PlaceAtSpawn(ClientSession s, List<ClientSession> all)
        {
            foreach (var (x, y) in SPAWNS)
            {
                bool taken = false;
                foreach (var o in all)
                    if (o != s && o.LoggedIn && o.X == x && o.Y == y) { taken = true; break; }
                if (taken) continue;

                s.X = x;
                s.Y = y;
                return;
            }
            s.X = SPAWNS[0].x;
            s.Y = SPAWNS[0].y;
        }

        /// <summary>[10주차] 판 로그에 사건 하나</summary>
        private void AddEvent(string type, string who, string? item = null, int? points = null,
                              int? x = null, int? y = null, int? score = null, int? wave = null,
                              string? target = null, string? enemy = null)
        {
            if (!InRound && type != "fail" && type != "clear") return;

            _events.Add(new RoundEvent
            {
                T      = Math.Round((DateTime.Now - _roundStartedAt).TotalSeconds, 1),
                Type   = type,
                Who    = who,
                Item   = item,
                Points = points,
                X      = x,
                Y      = y,
                Score  = score,
                Wave   = wave ?? _wave,
                Target = target,
                Enemy  = enemy,
            });
        }

        /// <summary>화면 알림줄 (TCP)</summary>
        private static void Notify(string kind, string message)
        {
            GameServer.Instance.Broadcast(new EventPacket { Kind = kind, Message = message });
        }
    }
}
