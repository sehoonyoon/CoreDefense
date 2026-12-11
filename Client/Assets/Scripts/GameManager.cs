using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CoreDefense
{
    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  코어 디펜스 클라이언트 (배틀아레나 클라이언트 v5 를 협동 슈터로 바꾼 것)
    ///
    ///  배틀아레나에서 그대로 가져온 것
    ///    · 씬 없이 코드로 화면을 만드는 구조 (Bootstrap → GameManager)
    ///    · TCP 로그인 · 알림 / UDP 위치 (NetworkClient · UdpNetworkClient)
    ///    · 방향만 보내고 예측 → 서버 AckSeq 로 보정 (6주차)
    ///    · 판 시작 · 끝은 서버 신호를 따름 (8주차)
    ///
    ///  새로 넣은 것
    ///    · Space 사격 — "쏘고 싶다" 만 보냄. 총알 · 명중은 서버가 만들고 판정
    ///    · Q 스킬 · 1/2 아이템(나만 / 팀에 나눔) — TCP
    ///    · 적 · 총알 · 코어 · 체력바 · 쓰러짐 · 부활 진행 표시
    ///
    ///  ★ 이 클라이언트는 판정을 하나도 하지 않습니다
    ///    체력 · 명중 · 점수 · 아이템 효과는 전부 서버 값을 그리기만 합니다.
    ///    예외는 내 위치 예측 하나 — 서버와 같은 규칙(StepGrid)으로 미리 움직여 보고 맞춥니다.
    ///
    ///  조작
    ///    방향키 / WASD   이동 (마지막으로 움직인 쪽을 바라봄)
    ///    Space           바라보는 쪽으로 사격 (누르고 있으면 연사)
    ///    Q               역할 스킬
    ///    1 / 2           들고 있는 아이템 — 1 나만 · 2 팀 전체에 나눔
    ///    T               역할 바꾸기 (다시 접속)
    ///    P               예측 끄기 / 켜기 (수업 시연용)
    ///    R               다시 접속
    ///    ESC             종료
    /// ═══════════════════════════════════════════════
    /// </summary>
    public class GameManager : MonoBehaviour
    {
        // ─────────────────────────────────────────
        // 네트워크
        // ─────────────────────────────────────────
        private NetworkClient    _network;
        private UdpNetworkClient _udp;
        private int    _myId;
        private string _nickname = "Player";
        private int    _wantRole = -1;      // -1 이면 서버가 빈 역할로
        private int    _myRole;

        // ─────────────────────────────────────────
        // 내 캐릭터 예측 (6주차 그대로)
        // ─────────────────────────────────────────
        private struct PendingInput
        {
            public int Seq;
            public int Dx;
            public int Dy;
        }

        private readonly PlayerState        _me      = new PlayerState();
        private readonly List<PendingInput> _pending = new List<PendingInput>();
        private bool  _haveServerPos;
        private bool  _predictOn = true;
        private int   _corrections;
        private int   _lastAck;
        private int   _faceX, _faceY = 1;   // 예측한 바라보는 방향
        private float _inputTimer;
        private float _keepaliveTimer;
        private int   _score;

        // ─────────────────────────────────────────
        // 화면 오브젝트
        // ─────────────────────────────────────────
        private class PlayerView
        {
            public GameObject     Root;
            public SpriteRenderer Body;
            public GameObject     Shield;
            public Transform      Face;
            public Transform      HpFill;
            public TextMesh       Label;
            public Vector3        Target;
        }

        private class EnemyView
        {
            public GameObject     Root;
            public Transform      HpFill;
            public Vector3        Target;
        }

        private readonly Dictionary<int, PlayerView> _players = new Dictionary<int, PlayerView>();
        private readonly Dictionary<int, EnemyView>  _enemies = new Dictionary<int, EnemyView>();
        private readonly Dictionary<int, GameObject> _items   = new Dictionary<int, GameObject>();
        private readonly List<GameObject>            _bulletPool = new List<GameObject>();
        private List<PlayerState> _lastPlayers = new List<PlayerState>();

        private WorldState _world = new WorldState();
        private Transform  _coreHpFill;
        private SpriteRenderer _coreBody;
        private Transform  _boardRoot;
        private Transform  _worldRoot;     // 플레이어 · 적 · 총알 · 아이템을 모아 두는 부모 (Hierarchy 정리)

        // ─────────────────────────────────────────
        // UI
        // ─────────────────────────────────────────
        private Text  _scoreText, _waveText, _statusText, _coreText;
        private Image _coreBarFill;
        private Text  _meText, _teamText, _feedText, _predictText, _centerText;
        private Text  _resultText, _resultHint;
        private GameObject _resultPanel;
        private readonly List<string> _feed = new List<string>();
        private float _centerTimer;
        private float _nextRoundIn;
        private bool  _inResult;

        private const float CORE_BAR_WIDTH = 320f;

        // ═══════════════════════════════════════
        // 시작
        // ═══════════════════════════════════════
        private void Start()
        {
            Application.runInBackground = true;   // 창 두 개로 시험할 때 뒤 창도 계속 돌게

            _wantRole = ChooseRole();
            SetupCamera();
            BuildBoard();
            _worldRoot = new GameObject("World").transform;
            BuildUI();
            ShowCenter("서버에 접속하는 중...", 3f);
            ConnectToServer();
        }

        private async void ConnectToServer()
        {
            _network?.Disconnect();
            _udp?.Stop();
            _udp  = null;
            _myId = 0;
            ClearWorld();

            _nickname = ChooseNickname();
            _network  = new NetworkClient();

            bool ok = await _network.ConnectAsync(_nickname, _wantRole);

            if (ok)
            {
                SetStatus("● 서버 연결됨 · " + _nickname, new Color(0.18f, 0.85f, 0.44f));
            }
            else
            {
                SetStatus("● 서버 미연결", new Color(0.98f, 0.45f, 0.45f));
                AddFeed("<color=#ff8080>서버에 접속하지 못했습니다. GameServer 를 켠 뒤 R 키를 누르세요.</color>");
                ShowCenter("서버 미연결 — R 키로 다시 접속", 999f);
            }
        }

        /// <summary>닉네임 : 실행 인자 -nick 이름 &gt; (에디터) 저장된 이름 &gt; 무작위</summary>
        private static string ChooseNickname()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-nick" && !string.IsNullOrWhiteSpace(args[i + 1]))
                    return args[i + 1];

#if UNITY_EDITOR
            string saved = PlayerPrefs.GetString("CoreDefense.Nickname", "");
            if (string.IsNullOrEmpty(saved))
            {
                saved = "Player" + Random.Range(100, 999);
                PlayerPrefs.SetString("CoreDefense.Nickname", saved);
                PlayerPrefs.Save();
            }
            return saved;
#else
            return "Player" + Random.Range(100, 999);
#endif
        }

        /// <summary>역할 : 실행 인자 -role tank|dealer|healer &gt; 저장된 역할 &gt; 서버가 정함(-1)</summary>
        private static int ChooseRole()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] != "-role") continue;
                switch (args[i + 1].ToLower())
                {
                    case "tank":   case "0": return 0;
                    case "dealer": case "1": return 1;
                    case "healer": case "2": return 2;
                }
            }
            return PlayerPrefs.GetInt("CoreDefense.Role", -1);
        }

        // ═══════════════════════════════════════
        // 매 프레임
        // ═══════════════════════════════════════
        private void Update()
        {
            ProcessServerMessages();   // TCP
            ProcessWorld();            // UDP WORLD
            ProcessPlayers();          // UDP STATE (+ 내 예측 보정)
            ProcessEnemies();          // UDP ENEMIES
            ProcessBullets();          // UDP BULLETS
            ProcessItems();            // UDP ITEMS
            Interpolate();

            if (KeyInput.Pressed(KeyInput.K.Escape))
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
                return;
            }

            if (KeyInput.Pressed(KeyInput.K.R))
            {
                AddFeed("다시 접속합니다...");
                ConnectToServer();
                return;
            }

            if (KeyInput.Pressed(KeyInput.K.T))
            {
                _wantRole = (_myRole + 1) % 3;
                PlayerPrefs.SetInt("CoreDefense.Role", _wantRole);
                PlayerPrefs.Save();
                AddFeed($"역할을 {GameConfig.RoleNames[_wantRole]}(으)로 바꿔 다시 접속합니다");
                ConnectToServer();
                return;
            }

            if (KeyInput.Pressed(KeyInput.K.P))
            {
                _predictOn   = !_predictOn;
                _corrections = 0;
                AddFeed(_predictOn ? "예측 ON — 키를 누르면 바로 움직입니다"
                                   : "예측 OFF — 서버 답이 와야 움직입니다");
            }

            HandleInput();
            UpdateHud();
        }

        // ═══════════════════════════════════════
        // 입력
        //
        //   이동 · 사격    UDP MOVE  (MOVE_COOLDOWN 마다 한 번 — 서버 걸음 쿨타임과 같은 박자)
        //   스킬 · 아이템  TCP       (한 번 누른 게 사라지면 안 되니까)
        // ═══════════════════════════════════════
        private void HandleInput()
        {
            if (_udp == null || !_udp.IsRunning || _network == null) return;

            if (KeyInput.Pressed(KeyInput.K.Q))
                _ = _network.SendAsync(new { Type = 6 });

            if (KeyInput.Pressed(KeyInput.K.Alpha1) || KeyInput.Pressed(KeyInput.K.Keypad1))
                _ = _network.SendAsync(new { Type = 5, Share = false });

            if (KeyInput.Pressed(KeyInput.K.Alpha2) || KeyInput.Pressed(KeyInput.K.Keypad2))
                _ = _network.SendAsync(new { Type = 5, Share = true });

            _inputTimer     -= Time.deltaTime;
            _keepaliveTimer -= Time.deltaTime;
            if (_inputTimer > 0f) return;

            int dx = 0, dy = 0;
            if (KeyInput.Held(KeyInput.K.Up)    || KeyInput.Held(KeyInput.K.W)) dy =  1;
            if (KeyInput.Held(KeyInput.K.Down)  || KeyInput.Held(KeyInput.K.S)) dy = -1;
            if (KeyInput.Held(KeyInput.K.Left)  || KeyInput.Held(KeyInput.K.A)) dx = -1;
            if (KeyInput.Held(KeyInput.K.Right) || KeyInput.Held(KeyInput.K.D)) dx =  1;
            bool fire = KeyInput.Held(KeyInput.K.Space);

            if (dx == 0 && dy == 0 && !fire)
            {
                // 가만히 있어도 가끔 보냄 — 서버가 내 UDP 주소를 알아야 게임에 들어간 걸로 칩니다
                if (_keepaliveTimer <= 0f)
                {
                    _keepaliveTimer = GameConfig.KEEPALIVE_SEC;
                    _udp.SendInput(0, 0, false);
                }
                return;
            }

            _inputTimer     = GameConfig.MOVE_COOLDOWN;
            _keepaliveTimer = GameConfig.KEEPALIVE_SEC;

            int seq = _udp.SendInput(dx, dy, fire);
            if (seq == 0) return;

            if (dx != 0 || dy != 0)
            {
                _faceX = dx;
                _faceY = dy;
                _pending.Add(new PendingInput { Seq = seq, Dx = dx, Dy = dy });

                // 예측 : 서버와 같은 계산을 먼저 해서 화면에 반영 (쓰러져 있으면 못 움직임)
                if (_predictOn && _haveServerPos && !_me.Down)
                    StepGrid(_me, dx, dy);
            }
        }

        /// <summary>
        /// 서버와 똑같은 이동 계산
        ///
        ///   서버 : nx = Clamp(...) → 코어 칸이 아니면 이동   (GameLoop.StepPlayers)
        ///   클라 : 아래와 같음
        ///
        /// 배틀아레나 때 "벽이 생기면 이 함수에도 같이 넣어야 한다" 던 그 자리에 코어를 넣었습니다.
        ///
        /// ★ 서버는 "적이 있는 칸" 도 막습니다. 적 위치는 서버가 더 정확히 알기 때문에
        ///   여기서는 일부러 넣지 않았습니다. 적에게 부딪히면 예측이 한 칸 틀리고,
        ///   다음 STATE 의 AckSeq 로 바로 제자리로 맞춰집니다. (화면 오른쪽 아래 "보정" 숫자가 오름)
        /// </summary>
        private static void StepGrid(PlayerState p, int dx, int dy)
        {
            int nx = Mathf.Clamp(p.X + dx, 0, GameConfig.MAP_WIDTH  - 1);
            int ny = Mathf.Clamp(p.Y + dy, 0, GameConfig.MAP_HEIGHT - 1);
            if (GameConfig.IsCore(nx, ny)) return;
            p.X = nx;
            p.Y = ny;
        }

        /// <summary>서버 위치 + 아직 확인 안 된 입력 = 지금 내 위치 (6주차)</summary>
        private void ReconcileLocal(int serverX, int serverY, int ackSeq)
        {
            _pending.RemoveAll(i => i.Seq <= ackSeq);

            if (!_predictOn || !_haveServerPos || _me.Down)
            {
                _me.X = serverX;
                _me.Y = serverY;
                _haveServerPos = true;
                return;
            }

            int beforeX = _me.X, beforeY = _me.Y;

            _me.X = serverX;
            _me.Y = serverY;
            for (int i = 0; i < _pending.Count; i++)
                StepGrid(_me, _pending[i].Dx, _pending[i].Dy);

            if (_me.X != beforeX || _me.Y != beforeY) _corrections++;
        }

        // ═══════════════════════════════════════
        // TCP 메시지
        // ═══════════════════════════════════════
        private void ProcessServerMessages()
        {
            if (_network == null) return;

            while (_network.TryGetMessage(out string json))
            {
                int type = JsonUtilityWrapper.GetInt(json, "Type");

                switch (type)
                {
                    case 11:   // 환영
                    {
                        AddFeed(JsonUtilityWrapper.GetString(json, "Message"));

                        string serverNick = JsonUtilityWrapper.GetString(json, "Nickname");
                        if (!string.IsNullOrEmpty(serverNick)) _nickname = serverNick;

                        _myId   = JsonUtilityWrapper.GetInt(json, "PlayerId");
                        _myRole = Mathf.Clamp(JsonUtilityWrapper.GetInt(json, "Role"), 0, 2);

                        if (_myId > 0)
                        {
                            _udp?.Stop();
                            _udp = new UdpNetworkClient();
                            _udp.Start(_myId);
                            _pending.Clear();
                            _haveServerPos  = false;
                            _corrections    = 0;
                            _lastAck        = 0;
                            _keepaliveTimer = 0f;     // 바로 한 번 보내서 서버에 UDP 주소를 알림
                            SetStatus($"● {_nickname} · {GameConfig.RoleNames[_myRole]}", GameConfig.RoleColors[_myRole]);
                            AddFeed($"역할 : <color=#{Hex(GameConfig.RoleColors[_myRole])}>{GameConfig.RoleNames[_myRole]}</color> · 스킬(Q) {GameConfig.SkillNames[_myRole]}");
                        }
                        break;
                    }

                    case 12:   // 채팅 · 랭킹 알림
                        AddFeed($"<color=#ffe08a>{JsonUtilityWrapper.GetString(json, "Nickname")}</color> : {JsonUtilityWrapper.GetString(json, "Message")}");
                        break;

                    case 20:   // 입장
                    case 21:   // 퇴장
                        AddFeed(JsonUtilityWrapper.GetString(json, "Message"));
                        break;

                    case 30:   // 아이템 주움
                    {
                        int who  = JsonUtilityWrapper.GetInt(json, "PlayerId");
                        int kind = Mathf.Clamp(JsonUtilityWrapper.GetInt(json, "ItemType"), 0, 2);
                        string name = GameConfig.ItemNames[kind];
                        AddFeed(who == _myId
                            ? $"<color=#{Hex(GameConfig.ItemColors[kind])}>{name}</color> 획득! — 1 나만 · 2 팀에 나눔"
                            : $"{JsonUtilityWrapper.GetString(json, "Nickname")} : {name} 획득");
                        break;
                    }

                    case 31:   // 점수판
                        ApplyScoreBoard(JsonUtilityWrapper.GetString(json, "Board"));
                        break;

                    case 40:   // 게임 시작
                    {
                        int round = JsonUtilityWrapper.GetInt(json, "RoundNo");
                        _inResult = false;
                        _resultPanel.SetActive(false);
                        _score = 0;
                        AddFeed($"── {round}번째 게임 시작! 코어를 지키세요 ──");
                        break;
                    }

                    case 41:   // 게임 끝
                        _nextRoundIn = JsonUtilityWrapper.GetInt(json, "NextInSec");
                        ShowResult(json);
                        break;

                    case 42:   // 웨이브
                    {
                        int  wave    = JsonUtilityWrapper.GetInt(json, "Wave");
                        int  max     = JsonUtilityWrapper.GetInt(json, "MaxWave");
                        bool cleared = JsonUtilityWrapper.GetString(json, "Cleared") == "true";
                        if (cleared)
                        {
                            ShowCenter($"웨이브 {wave} 클리어!", 2.5f);
                            AddFeed($"<color=#8affa0>웨이브 {wave} 클리어 — 쓰러진 동료가 일어납니다</color>");
                        }
                        else
                        {
                            ShowCenter($"웨이브 {wave} / {max}", 2f);
                            AddFeed($"웨이브 {wave} 시작 — 적 {JsonUtilityWrapper.GetInt(json, "Total")}마리");
                        }
                        break;
                    }

                    case 43:   // 사건 알림
                    {
                        string kind = JsonUtilityWrapper.GetString(json, "Kind");
                        AddFeed($"<color=#{EventColor(kind)}>{JsonUtilityWrapper.GetString(json, "Message")}</color>");
                        break;
                    }

                    case 44:   // 대기 · 카운트다운
                    {
                        int sec = JsonUtilityWrapper.GetInt(json, "Seconds");
                        string msg = JsonUtilityWrapper.GetString(json, "Message");
                        if (sec > 0) { _inResult = false; _resultPanel.SetActive(false); }
                        AddFeed(msg);
                        break;
                    }
                }
            }
        }

        private static string EventColor(string kind)
        {
            switch (kind)
            {
                case "combo":  return "ffd75e";
                case "down":   return "ff7a7a";
                case "revive": return "8affa0";
                case "share":  return "7fe8ff";
                case "skill":  return "c9a2ff";
                case "core":   return "ffa040";
                default:       return "e0e6ff";
            }
        }

        private void ApplyScoreBoard(string board)
        {
            if (string.IsNullOrEmpty(board)) return;
            foreach (string row in board.Split('|'))
            {
                string[] f = row.Split(',');
                if (f.Length < 3) continue;
                if (int.TryParse(f[0], out int id) && id == _myId && int.TryParse(f[2], out int s))
                    _score = s;
            }
        }

        // ═══════════════════════════════════════
        // UDP — 그리기
        // ═══════════════════════════════════════
        private void ProcessWorld()
        {
            if (_udp == null || !_udp.IsRunning) return;
            if (!_udp.TryGetLatestWorld(out WorldState w)) return;
            _world = w;

            float ratio = Mathf.Clamp01(w.CoreHp / (float)w.CoreMaxHp);
            SetBar(_coreHpFill, 2f, ratio);
            if (_coreBody != null)
                _coreBody.color = Color.Lerp(new Color(1f, 0.3f, 0.3f), GameConfig.ColorCore, ratio);
        }

        private void ProcessPlayers()
        {
            if (_udp == null || !_udp.IsRunning) return;
            if (!_udp.TryGetLatestState(out List<PlayerState> players, out int ackSeq)) return;

            _lastAck     = ackSeq;
            _lastPlayers = players;

            var alive = new HashSet<int>();
            foreach (var p in players)
            {
                alive.Add(p.PlayerId);
                bool mine = p.PlayerId == _myId;

                if (mine)
                {
                    // 서버 값 그대로 쓰는 것들
                    _me.PlayerId = p.PlayerId;  _me.Nickname = p.Nickname;
                    _me.Hp = p.Hp;  _me.MaxHp = p.MaxHp;  _me.Role = p.Role;  _me.Down = p.Down;
                    _me.Item = p.Item;  _me.ShieldSec = p.ShieldSec;  _me.MultiSec = p.MultiSec;
                    _me.RevivePct = p.RevivePct;  _me.SkillSec = p.SkillSec;
                    _myRole = p.Role;

                    // 위치만 예측 보정
                    ReconcileLocal(p.X, p.Y, ackSeq);
                    if (!_predictOn) { _faceX = p.FaceX; _faceY = p.FaceY; }
                }

                if (!_players.TryGetValue(p.PlayerId, out PlayerView v))
                {
                    v = CreatePlayerView(p, mine);
                    _players[p.PlayerId] = v;
                }

                v.Target = mine ? _me.WorldPosition : p.WorldPosition;
                UpdatePlayerView(v, p, mine);
            }

            var gone = new List<int>();
            foreach (int id in _players.Keys) if (!alive.Contains(id)) gone.Add(id);
            foreach (int id in gone)
            {
                if (_players[id].Root != null) Destroy(_players[id].Root);
                _players.Remove(id);
            }
        }

        private void ProcessEnemies()
        {
            if (_udp == null || !_udp.IsRunning) return;
            if (!_udp.TryGetLatestEnemies(out List<EnemyState> enemies)) return;

            var alive = new HashSet<int>();
            foreach (var e in enemies)
            {
                alive.Add(e.Id);
                Vector3 pos = PlayerState.GridToWorld(e.X, e.Y);

                if (!_enemies.TryGetValue(e.Id, out EnemyView v))
                {
                    v = CreateEnemyView(e, pos);
                    _enemies[e.Id] = v;
                }

                v.Target = pos;
                SetBar(v.HpFill, 0.7f, e.Hp / (float)e.MaxHp);
            }

            var gone = new List<int>();
            foreach (int id in _enemies.Keys) if (!alive.Contains(id)) gone.Add(id);
            foreach (int id in gone)
            {
                if (_enemies[id].Root != null) Destroy(_enemies[id].Root);
                _enemies.Remove(id);
            }
        }

        private void ProcessBullets()
        {
            if (_udp == null || !_udp.IsRunning) return;
            if (!_udp.TryGetLatestBullets(out List<Vector2Int> bullets)) return;

            // 총알은 많고 금방 사라져서 만들고 지우지 않고 돌려씁니다 (풀)
            while (_bulletPool.Count < bullets.Count)
            {
                GameObject go = MakeSprite(_worldRoot, "Bullet", SpriteFactory.Circle, GameConfig.ColorBullet,
                                           Vector3.zero, Vector3.one * 0.24f, 15);
                _bulletPool.Add(go);
            }

            for (int i = 0; i < _bulletPool.Count; i++)
            {
                bool on = i < bullets.Count;
                _bulletPool[i].SetActive(on);
                if (on) _bulletPool[i].transform.position = PlayerState.GridToWorld(bullets[i].x, bullets[i].y);
            }
        }

        private void ProcessItems()
        {
            if (_udp == null || !_udp.IsRunning) return;
            if (!_udp.TryGetLatestItems(out List<ItemState> items)) return;

            var alive = new HashSet<int>();
            foreach (var it in items)
            {
                alive.Add(it.ItemId);
                if (_items.ContainsKey(it.ItemId)) continue;

                Vector3 pos = PlayerState.GridToWorld(it.X, it.Y);
                GameObject go = MakeSprite(_worldRoot, $"Item_{it.ItemId}", SpriteFactory.Square,
                                           GameConfig.ItemColors[it.Type], pos, Vector3.one * 0.42f, 5);
                go.transform.rotation = Quaternion.Euler(0, 0, 45f);   // 마름모

                TextMesh letter = MakeLabel(null, GameConfig.ItemLetters[it.Type], pos, new Color(0.1f, 0.1f, 0.15f), 0.07f);
                letter.transform.SetParent(go.transform, true);

                _items[it.ItemId] = go;
            }

            var gone = new List<int>();
            foreach (int id in _items.Keys) if (!alive.Contains(id)) gone.Add(id);
            foreach (int id in gone)
            {
                if (_items[id] != null) Destroy(_items[id]);
                _items.Remove(id);
            }
        }

        /// <summary>서버는 30번/초, 화면은 60번/초 이상 — 사이를 부드럽게 (5주차 보간)</summary>
        private void Interpolate()
        {
            float t = Time.deltaTime * 14f;
            foreach (var pair in _players)
            {
                if (pair.Value.Root == null) continue;
                if (pair.Key == _myId) pair.Value.Target = _me.WorldPosition;   // 예측 위치는 프레임마다 바뀜
                pair.Value.Root.transform.position = Vector3.Lerp(pair.Value.Root.transform.position, pair.Value.Target, t);
            }
            foreach (var v in _enemies.Values)
            {
                if (v.Root == null) continue;
                v.Root.transform.position = Vector3.Lerp(v.Root.transform.position, v.Target, Time.deltaTime * 10f);
            }

            // 내 캐릭터 바라보는 방향은 예측값으로 바로
            if (_myId != 0 && _players.TryGetValue(_myId, out PlayerView me) && me.Face != null)
                me.Face.localPosition = FaceOffset(_faceX, _faceY);
        }

        // ═══════════════════════════════════════
        // 오브젝트 만들기
        // ═══════════════════════════════════════
        private PlayerView CreatePlayerView(PlayerState p, bool mine)
        {
            var v = new PlayerView();
            v.Root = new GameObject($"Player_{p.PlayerId}");
            v.Root.transform.SetParent(_worldRoot, false);
            v.Root.transform.position = mine ? _me.WorldPosition : p.WorldPosition;
            Transform r = v.Root.transform;

            if (mine)   // 내 캐릭터는 흰 테두리
                MakeSprite(r, "Outline", SpriteFactory.Circle, Color.white, Vector3.zero, Vector3.one * 0.95f, 9);

            v.Body = MakeSprite(r, "Body", SpriteFactory.Circle, GameConfig.RoleColors[p.Role],
                                Vector3.zero, Vector3.one * 0.8f, 10).GetComponent<SpriteRenderer>();

            v.Face = MakeSprite(r, "Face", SpriteFactory.Circle, Color.white,
                                FaceOffset(p.FaceX, p.FaceY), Vector3.one * 0.22f, 11).transform;

            v.Shield = MakeSprite(r, "Shield", SpriteFactory.Circle, new Color(0.4f, 0.9f, 1f, 0.35f),
                                  Vector3.zero, Vector3.one * 1.2f, 12);

            MakeSprite(r, "HpBg", SpriteFactory.Square, new Color(0.05f, 0.05f, 0.08f),
                       new Vector3(0, -0.55f, 0), new Vector3(0.84f, 0.12f, 1), 13);
            v.HpFill = MakeSprite(r, "HpFill", SpriteFactory.Square, new Color(0.35f, 0.95f, 0.45f),
                                  new Vector3(0, -0.55f, 0), new Vector3(0.8f, 0.08f, 1), 14).transform;

            // 이름표는 작게 — 동료가 바로 위 칸에 서도 덜 겹치게
            v.Label = MakeLabel(r, p.Nickname, v.Root.transform.position + new Vector3(0, 0.6f, 0),
                                mine ? Color.white : GameConfig.RoleColors[p.Role], 0.05f);
            return v;
        }

        private void UpdatePlayerView(PlayerView v, PlayerState p, bool mine)
        {
            v.Body.color = p.Down ? GameConfig.ColorDown : GameConfig.RoleColors[p.Role];
            v.Shield.SetActive(p.ShieldSec > 0 && !p.Down);
            v.Face.gameObject.SetActive(!p.Down);
            if (!mine) v.Face.localPosition = FaceOffset(p.FaceX, p.FaceY);

            SetBar(v.HpFill, 0.8f, p.Hp / (float)p.MaxHp);

            string tag = GameConfig.RoleNames[p.Role].Substring(0, 1);
            v.Label.text = p.Down
                ? $"{p.Nickname} 쓰러짐 {p.RevivePct}%"
                : $"[{tag}] {p.Nickname}{(p.MultiSec > 0 ? " ×3" : "")}";
        }

        private EnemyView CreateEnemyView(EnemyState e, Vector3 pos)
        {
            var v = new EnemyView();
            v.Root   = new GameObject($"Enemy_{e.Id}");
            v.Root.transform.SetParent(_worldRoot, false);
            v.Root.transform.position = pos;
            v.Target = pos;

            float size = GameConfig.EnemySizes[e.Type];
            MakeSprite(v.Root.transform, "Body", SpriteFactory.Square, GameConfig.EnemyColors[e.Type],
                       Vector3.zero, Vector3.one * size, 8);

            MakeSprite(v.Root.transform, "HpBg", SpriteFactory.Square, new Color(0.05f, 0.05f, 0.08f),
                       new Vector3(0, size * 0.5f + 0.12f, 0), new Vector3(0.74f, 0.1f, 1), 13);
            v.HpFill = MakeSprite(v.Root.transform, "HpFill", SpriteFactory.Square, new Color(1f, 0.35f, 0.35f),
                                  new Vector3(0, size * 0.5f + 0.12f, 0), new Vector3(0.7f, 0.07f, 1), 14).transform;
            return v;
        }

        /// <summary>바라보는 방향 표시 점의 위치</summary>
        private static Vector3 FaceOffset(int fx, int fy)
        {
            var d = new Vector2(fx, fy);
            if (d == Vector2.zero) d = Vector2.up;
            d = d.normalized * 0.32f;
            return new Vector3(d.x, d.y, 0);
        }

        /// <summary>체력바 채우기 — 왼쪽 끝을 고정하고 줄입니다</summary>
        private static void SetBar(Transform fill, float width, float ratio)
        {
            if (fill == null) return;
            ratio = Mathf.Clamp01(ratio);
            Vector3 s = fill.localScale;
            fill.localScale    = new Vector3(width * ratio, s.y, 1);
            Vector3 p = fill.localPosition;
            fill.localPosition = new Vector3(-width * 0.5f + width * ratio * 0.5f, p.y, p.z);
        }

        private static GameObject MakeSprite(Transform parent, string name, Sprite sprite, Color color,
                                             Vector3 localPos, Vector3 scale, int order)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale    = scale;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite       = sprite;
            sr.color        = color;
            sr.sortingOrder = order;
            return go;
        }

        private static TextMesh MakeLabel(Transform parent, string text, Vector3 worldPos, Color color, float size)
        {
            var go = new GameObject("Label");
            go.SetActive(false);   // 글꼴을 넣기 전에 그리려다 "No Font Asset" 경고가 나지 않게, 다 만든 뒤에 켬
            if (parent != null) go.transform.SetParent(parent, true);
            go.transform.position = worldPos;

            var tm = go.AddComponent<TextMesh>();
            tm.font          = UIBuilder.DefaultFont;     // 글꼴을 지정해야 한글이 보입니다
            tm.text          = text;
            tm.fontSize      = 48;
            tm.characterSize = size;
            tm.anchor        = TextAnchor.MiddleCenter;
            tm.alignment     = TextAlignment.Center;
            tm.color         = color;

            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                if (tm.font != null) mr.material = tm.font.material;
                mr.sortingOrder = 20;
            }
            go.SetActive(true);
            return tm;
        }

        private void ClearWorld()
        {
            foreach (var v in _players.Values) if (v.Root != null) Destroy(v.Root);
            foreach (var v in _enemies.Values) if (v.Root != null) Destroy(v.Root);
            foreach (var go in _items.Values)  if (go != null) Destroy(go);
            foreach (var go in _bulletPool)    if (go != null) go.SetActive(false);
            _players.Clear();
            _enemies.Clear();
            _items.Clear();
            _lastPlayers = new List<PlayerState>();
            _pending.Clear();
            _haveServerPos = false;
            _score = 0;
            _world = new WorldState();
        }

        // ═══════════════════════════════════════
        // 맵 · 카메라
        // ═══════════════════════════════════════
        private void SetupCamera()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                var camObj = new GameObject("Main Camera");
                camObj.tag = "MainCamera";
                cam = camObj.AddComponent<Camera>();
            }

            cam.orthographic       = true;
            cam.orthographicSize   = GameConfig.MAP_HEIGHT * 0.5f + 1.8f;
            cam.transform.position = new Vector3(0, 0, -10);
            cam.backgroundColor    = GameConfig.ColorBackground;
            cam.clearFlags         = CameraClearFlags.SolidColor;
        }

        private void BuildBoard()
        {
            _boardRoot = new GameObject("Board").transform;

            MakeSprite(_boardRoot, "Background", SpriteFactory.Square, GameConfig.ColorBoard, Vector3.zero,
                       new Vector3(GameConfig.MAP_WIDTH + 0.6f, GameConfig.MAP_HEIGHT + 0.6f, 1f), -10);

            for (int y = 0; y < GameConfig.MAP_HEIGHT; y++)
                for (int x = 0; x < GameConfig.MAP_WIDTH; x++)
                    if (!GameConfig.IsCore(x, y))
                        MakeSprite(_boardRoot, $"Grid_{x}_{y}", SpriteFactory.Circle, GameConfig.ColorGrid,
                                   PlayerState.GridToWorld(x, y), Vector3.one * 0.12f, -5);

            // ── 코어 (2x2 칸 가운데) ──
            float c = (GameConfig.CORE_SIZE - 1) * 0.5f;
            Vector3 corePos = PlayerState.GridToWorld(GameConfig.CORE_X + c, GameConfig.CORE_Y + c);

            MakeSprite(_boardRoot, "CoreGlow", SpriteFactory.Circle, new Color(0.3f, 0.95f, 0.95f, 0.15f),
                       corePos, Vector3.one * 2.6f, -2);
            _coreBody = MakeSprite(_boardRoot, "Core", SpriteFactory.Square, GameConfig.ColorCore,
                                   corePos, Vector3.one * 1.7f, 1).GetComponent<SpriteRenderer>();
            MakeSprite(_boardRoot, "CoreInner", SpriteFactory.Square, new Color(0.05f, 0.15f, 0.2f),
                       corePos, Vector3.one * 1.1f, 2);
            // "CORE" 글자는 뺐습니다 — 코어 옆 칸에 선 플레이어 이름표와 겹쳐서. 위의 체력바 · HUD "코어 N/80" 으로 충분

            Transform bar = new GameObject("CoreBar").transform;
            bar.SetParent(_boardRoot, false);
            bar.localPosition = corePos + new Vector3(0, 1.25f, 0);
            MakeSprite(bar, "Bg", SpriteFactory.Square, new Color(0.05f, 0.05f, 0.08f), Vector3.zero, new Vector3(2.06f, 0.2f, 1), 3);
            _coreHpFill = MakeSprite(bar, "Fill", SpriteFactory.Square, GameConfig.ColorCore, Vector3.zero, new Vector3(2f, 0.14f, 1), 4).transform;
        }

        // ═══════════════════════════════════════
        // UI
        // ═══════════════════════════════════════
        private void BuildUI()
        {
            Canvas canvas = UIBuilder.CreateCanvas("GameCanvas");
            Transform root = canvas.transform;

            UIBuilder.CreatePanel(root, "TopBar", new Color(0.11f, 0.14f, 0.28f, 0.95f),
                new Vector2(0, 1), new Vector2(1, 1), new Vector2(0.5f, 1), Vector2.zero, new Vector2(0, 56));

            _scoreText = UIBuilder.CreateText(root, "Score", "점수  0", 28, new Color(0.98f, 0.91f, 0.58f),
                new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(24, -10), new Vector2(260, 36),
                TextAnchor.MiddleLeft, FontStyle.Bold);

            _waveText = UIBuilder.CreateText(root, "Wave", "대기 중", 28, Color.white,
                new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -10), new Vector2(520, 36),
                TextAnchor.MiddleCenter, FontStyle.Bold);

            _statusText = UIBuilder.CreateText(root, "Status", "● 접속 중...", 20, new Color(0.98f, 0.45f, 0.45f),
                new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-24, -12), new Vector2(380, 32),
                TextAnchor.MiddleRight);

            // 코어 체력 (상단 가운데)
            Image barBg = UIBuilder.CreatePanel(root, "CoreBarBg", new Color(0.05f, 0.05f, 0.1f, 0.9f),
                new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -62), new Vector2(CORE_BAR_WIDTH + 4, 16));
            _coreBarFill = UIBuilder.CreatePanel(barBg.transform, "CoreBarFill", GameConfig.ColorCore,
                new Vector2(0, 0), new Vector2(0, 1), new Vector2(0, 0.5f), new Vector2(2, 0), new Vector2(CORE_BAR_WIDTH, -4));
            _coreText = UIBuilder.CreateText(root, "CoreText", "", 16, Color.white,
                new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -80), new Vector2(300, 24),
                TextAnchor.MiddleCenter);

            // 팀 (오른쪽 위)
            _teamText = UIBuilder.CreateText(root, "Team", "", 17, new Color(0.85f, 0.88f, 0.98f),
                new Vector2(1, 1), new Vector2(1, 1), new Vector2(1, 1), new Vector2(-16, -66), new Vector2(260, 120),
                TextAnchor.UpperRight);

            // 알림줄 (왼쪽 위)
            _feedText = UIBuilder.CreateText(root, "Feed", "", 16, new Color(0.85f, 0.88f, 0.98f),
                new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(16, -66), new Vector2(420, 170),
                TextAnchor.UpperLeft);
            _feedText.horizontalOverflow = HorizontalWrapMode.Wrap;   // 긴 알림은 칸 안에서 줄바꿈

            // 내 상태 (왼쪽 아래)
            _meText = UIBuilder.CreateText(root, "Me", "", 19, Color.white,
                new Vector2(0, 0), new Vector2(0, 0), new Vector2(0, 0), new Vector2(20, 44), new Vector2(560, 100),
                TextAnchor.LowerLeft);

            _predictText = UIBuilder.CreateText(root, "Predict", "", 14, new Color(0.55f, 0.85f, 0.98f),
                new Vector2(1, 0), new Vector2(1, 0), new Vector2(1, 0), new Vector2(-16, 44), new Vector2(420, 24),
                TextAnchor.MiddleRight);

            UIBuilder.CreateText(root, "Help",
                "방향키 이동 · Space 사격 · Q 스킬 · 1 아이템(나) · 2 아이템(팀) · T 역할 바꾸기 · R 재접속 · ESC 종료",
                16, new Color(0.55f, 0.60f, 0.75f),
                new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 12), new Vector2(1100, 26),
                TextAnchor.MiddleCenter);

            _centerText = UIBuilder.CreateText(root, "Center", "", 46, Color.white,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 150), new Vector2(900, 70),
                TextAnchor.MiddleCenter, FontStyle.Bold);

            // 결과 화면
            Image panel = UIBuilder.CreatePanel(root, "ResultPanel", new Color(0.05f, 0.06f, 0.14f, 0.94f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640, 440));
            _resultPanel = panel.gameObject;
            _resultText = UIBuilder.CreateText(_resultPanel.transform, "ResultText", "", 24, Color.white,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 30), new Vector2(600, 340),
                TextAnchor.MiddleCenter, FontStyle.Bold);
            _resultHint = UIBuilder.CreateText(_resultPanel.transform, "ResultHint", "", 20, new Color(0.6f, 0.65f, 0.8f),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -180), new Vector2(600, 36),
                TextAnchor.MiddleCenter);
            _resultPanel.SetActive(false);
        }

        private void UpdateHud()
        {
            _scoreText.text = $"점수  {_score}";

            // ── 가운데 위 : 웨이브 · 단계 ──
            switch (_world.Phase)
            {
                case 1:  _waveText.text = $"{_world.RemainSec}초 뒤 시작"; break;
                case 2:  _waveText.text = $"웨이브 {_world.Wave} · 남은 적 {_world.EnemiesLeft}"; break;
                case 3:  _waveText.text = $"웨이브 {_world.Wave} 클리어 · 다음까지 {_world.RemainSec}초"; break;
                case 4:  _waveText.text = "결과"; break;
                default: _waveText.text = _myId == 0 ? "접속 중" : "같이 할 사람을 기다리는 중"; break;
            }

            float ratio = Mathf.Clamp01(_world.CoreHp / (float)_world.CoreMaxHp);
            _coreBarFill.rectTransform.sizeDelta = new Vector2(CORE_BAR_WIDTH * ratio, -4);
            _coreBarFill.color = Color.Lerp(new Color(1f, 0.3f, 0.3f), GameConfig.ColorCore, ratio);
            _coreText.text = _world.Phase == 0 ? "" : $"코어 {_world.CoreHp} / {_world.CoreMaxHp}";

            // ── 내 상태 ──
            if (_myId != 0 && _haveServerPos)
            {
                string role = $"<color=#{Hex(GameConfig.RoleColors[_myRole])}>{GameConfig.RoleNames[_myRole]}</color>";
                string hp   = _me.Down ? $"<color=#ff7a7a>쓰러짐 — 동료를 기다리세요 {_me.RevivePct}%</color>"
                                       : $"체력 {_me.Hp} / {_me.MaxHp}";
                string item = _me.Item < 0 ? "아이템 없음"
                            : $"아이템 <color=#{Hex(GameConfig.ItemColors[_me.Item])}>{GameConfig.ItemNames[_me.Item]}</color>  (1 나만 · 2 팀에 나눔)";
                string skill = _me.SkillSec > 0 ? $"스킬 {GameConfig.SkillNames[_myRole]} {_me.SkillSec}초"
                                                : $"스킬 {GameConfig.SkillNames[_myRole]} <color=#8affa0>준비됨 (Q)</color>";
                string buffs = "";
                if (_me.ShieldSec > 0) buffs += $"  <color=#7fe8ff>보호막 {_me.ShieldSec}초</color>";
                if (_me.MultiSec  > 0) buffs += $"  <color=#ffb050>멀티샷 {_me.MultiSec}초</color>";

                _meText.text = $"{role}  {hp}{buffs}\n{item}\n{skill}";
            }
            else _meText.text = "";

            // ── 팀 ──
            var sb = new System.Text.StringBuilder();
            foreach (var p in _lastPlayers)
            {
                string col = Hex(p.Down ? GameConfig.ColorDown : GameConfig.RoleColors[p.Role]);
                string st  = p.Down ? "쓰러짐" : $"{p.Hp}/{p.MaxHp}";
                sb.Append($"<color=#{col}>{p.Nickname} · {GameConfig.RoleNames[p.Role]} · {st}</color>\n");
            }
            _teamText.text = sb.ToString();

            // ── 예측 정보 (수업 시연용) ──
            _predictText.text = _predictOn
                ? $"예측 ON · 확인 안 됨 {_pending.Count} · 보정 {_corrections}회 · Ack {_lastAck}"
                : "예측 OFF (P)";

            // ── 가운데 큰 글씨 ──
            if (_centerTimer > 0f)
            {
                _centerTimer -= Time.deltaTime;
                Color c = _centerText.color;
                c.a = Mathf.Clamp01(_centerTimer * 2f);
                _centerText.color = c;
            }
            else if (_world.Phase == 1 && !_inResult)
            {
                _centerText.text  = $"{_world.RemainSec}";
                _centerText.color = Color.white;
            }
            else _centerText.text = "";

            // ── 결과 화면 카운트다운 ──
            if (_inResult)
            {
                _nextRoundIn -= Time.deltaTime;
                _resultHint.text = $"다음 게임까지 {Mathf.CeilToInt(Mathf.Max(0f, _nextRoundIn))}초";
            }
        }

        private void ShowResult(string json)
        {
            _inResult = true;

            string result = JsonUtilityWrapper.GetString(json, "Result");
            string reason = JsonUtilityWrapper.GetString(json, "Reason");
            int    wave   = JsonUtilityWrapper.GetInt(json, "Wave");
            string board  = JsonUtilityWrapper.GetString(json, "Board");
            bool   clear  = result == "CLEAR";

            var sb = new System.Text.StringBuilder();
            sb.Append(clear ? "<color=#8affa0>★ 클리어! ★</color>\n" : "<color=#ff7a7a>실패</color>\n");
            sb.Append($"<size=18>{reason} · 웨이브 {wave}</size>\n\n");

            int shown = 0;
            if (!string.IsNullOrEmpty(board))
            {
                foreach (string row in board.Split('|'))
                {
                    string[] f = row.Split(',');
                    if (f.Length < 5) continue;
                    bool me = f[1] == _nickname;
                    string line = $"{f[0]}위  {f[1]}  {f[2]}점 · {f[3]}처치 · 부활 {f[4]}";
                    sb.Append(me ? $"<color=#ffe08a>{line}  ← 나</color>\n" : line + "\n");
                    if (++shown >= 6) break;
                }
            }
            if (shown == 0) sb.Append("참가자 없음\n");

            _resultText.text = sb.ToString();
            _resultPanel.SetActive(true);
            AddFeed(clear ? "<color=#8affa0>── 클리어! ──</color>" : $"<color=#ff7a7a>── 실패 : {reason} ──</color>");
        }

        private void ShowCenter(string text, float seconds)
        {
            if (_centerText == null) return;
            _centerText.text  = text;
            _centerText.color = Color.white;
            _centerTimer      = seconds;
        }

        private void SetStatus(string text, Color color)
        {
            if (_statusText == null) return;
            _statusText.text  = text;
            _statusText.color = color;
        }

        private void AddFeed(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            _feed.Add(line);
            if (_feed.Count > 8) _feed.RemoveAt(0);
            if (_feedText != null) _feedText.text = string.Join("\n", _feed);
        }

        private static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

        private void OnApplicationQuit()
        {
            _network?.Disconnect();
            _udp?.Stop();
        }

        private void OnDestroy()
        {
            _network?.Disconnect();
            _udp?.Stop();
        }
    }
}
