namespace CoreDefenseServer
{
    /// <summary>
    /// TCP 패킷 종류
    ///
    /// ═══════════════════════════════════════════════
    ///  [기말] 배틀아레나 → 코어 디펜스
    ///
    ///  배틀아레나 패킷(1 ~ 41)은 번호와 뜻을 그대로 둡니다.
    ///  협동 게임에 필요한 것만 뒤에 붙였습니다.
    ///
    ///  TCP 로 보내는 기준 (수업 그대로)
    ///    "한 번 놓치면 게임이 틀어지는 것"  → TCP
    ///    "다음 틱에 또 오는 것"             → UDP
    ///
    ///    아이템 사용 · 스킬     한 번 누른 게 사라지면 안 됨   → TCP
    ///    웨이브 시작 · 끝       놓치면 화면이 어긋남          → TCP
    ///    이동 · 사격 입력       0.13초마다 또 옴              → UDP (MOVE)
    ///    적 · 총알 · 체력       매 틱 새로 보냄               → UDP (STATE 등)
    /// ═══════════════════════════════════════════════
    /// </summary>
    public static class PacketType
    {
        // ── 클라이언트 → 서버 ──
        public const int LOGIN    = 1;
        public const int CHAT     = 2;
        public const int USE_ITEM = 5;   // [기말] 들고 있는 아이템 쓰기 (나만 / 팀 전체)
        public const int SKILL    = 6;   // [기말] 역할 스킬 (탱커 방벽 · 딜러 난사 · 힐러 치유)

        // ── 서버 → 클라이언트 ──
        public const int WELCOME    = 11;
        public const int CHAT_ECHO  = 12;
        public const int PLAYER_IN  = 20;
        public const int PLAYER_OUT = 21;

        public const int TAKEN = 30;   // 누가 어떤 아이템을 주웠다
        public const int SCORE = 31;   // 점수판

        public const int ROUND_START = 40;   // 게임(한 판) 시작
        public const int ROUND_END   = 41;   // 게임 끝 — 결과(클리어 / 실패)와 순위

        // ── [기말] 협동 게임 진행 ──
        public const int WAVE  = 42;   // 웨이브 시작 / 클리어
        public const int EVENT = 43;   // 처치 · 협동 콤보 · 쓰러짐 · 부활 · 아이템 나눔 알림
        public const int LOBBY = 44;   // 대기 · 시작 카운트다운
    }

    /// <summary>
    /// UDP 패킷 종류 (문자열 기반)
    ///
    ///   클라 → 서버
    ///     MOVE|id|시퀀스|DX|DY|FIRE
    ///       DX, DY : -1 · 0 · 1   (가고 싶은 방향)
    ///       FIRE   : 0 · 1        (바라보는 쪽으로 쏘고 싶다)
    ///       ★ 좌표도, 총알 방향도 안 보냅니다. 서버가 정합니다. (6주차 원칙 그대로)
    ///
    ///   서버 → 클라
    ///     STATE|AckSeq|id,닉,x,y,hp,maxHp,역할,쓰러짐,아이템,보호막,멀티샷,부활진행,바라보는X,바라보는Y,스킬대기|...
    ///     ENEMIES|id,x,y,종류,hp,maxHp|...
    ///     BULLETS|x,y|...
    ///     ITEMS|id,x,y,종류|...
    ///     WORLD|코어hp|코어maxHp|웨이브|단계|남은적
    /// </summary>
    public static class UdpPacket
    {
        public const string MOVE    = "MOVE";
        public const string STATE   = "STATE";
        public const string ITEMS   = "ITEMS";
        public const string ENEMIES = "ENEMIES";
        public const string BULLETS = "BULLETS";
        public const string WORLD   = "WORLD";
    }

    /// <summary>역할 — 클라이언트의 enum Role 과 같은 번호</summary>
    public static class Role
    {
        public const int TANK   = 0;
        public const int DEALER = 1;
        public const int HEALER = 2;

        public static string Name(int role) => role switch
        {
            TANK   => "탱커",
            DEALER => "딜러",
            HEALER => "힐러",
            _      => "?",
        };
    }

    /// <summary>파워업 종류 — 클라이언트의 enum ItemType 과 같은 번호</summary>
    public static class PowerUp
    {
        public const int NONE      = -1;
        public const int MULTISHOT = 0;
        public const int SHIELD    = 1;
        public const int HEAL      = 2;

        public static string Name(int type) => type switch
        {
            MULTISHOT => "멀티샷",
            SHIELD    => "보호막",
            HEAL      => "회복",
            _         => "없음",
        };

        /// <summary>MongoDB 판 로그에 적을 영어 이름</summary>
        public static string Key(int type) => type switch
        {
            MULTISHOT => "multishot",
            SHIELD    => "shield",
            HEAL      => "heal",
            _         => "none",
        };
    }

    public class LoginPacket
    {
        public int    Type     { get; set; } = PacketType.LOGIN;
        public string Nickname { get; set; } = "";

        /// <summary>[기말] 원하는 역할 (-1 이면 서버가 빈 역할로 정해 줌)</summary>
        public int    Role     { get; set; } = -1;
    }

    public class ChatPacket
    {
        public int    Type    { get; set; } = PacketType.CHAT;
        public string Message { get; set; } = "";
    }

    /// <summary>[기말] 아이템 사용 — Share 가 true 면 팀 전체에 나눔</summary>
    public class UseItemPacket
    {
        public int  Type  { get; set; } = PacketType.USE_ITEM;
        public bool Share { get; set; }
    }

    /// <summary>[기말] 역할 스킬 사용</summary>
    public class SkillPacket
    {
        public int Type { get; set; } = PacketType.SKILL;
    }

    public class WelcomePacket
    {
        public int    Type      { get; set; } = PacketType.WELCOME;
        public int    PlayerId  { get; set; }
        public string Message   { get; set; } = "";
        public string Nickname  { get; set; } = "";
        public int    BestScore { get; set; }

        /// <summary>[기말] 서버가 확정한 역할</summary>
        public int    Role      { get; set; }
        /// <summary>[기말] DB 에 저장된 최고 웨이브</summary>
        public int    BestWave  { get; set; }
    }

    public class ChatEchoPacket
    {
        public int    Type     { get; set; } = PacketType.CHAT_ECHO;
        public string Nickname { get; set; } = "";
        public string Message  { get; set; } = "";
    }

    public class NoticePacket
    {
        public int    Type    { get; set; }
        public string Message { get; set; } = "";
    }

    /// <summary>아이템 획득 알림</summary>
    public class TakenPacket
    {
        public int    Type     { get; set; } = PacketType.TAKEN;
        public int    ItemId   { get; set; }
        public int    PlayerId { get; set; }
        public string Nickname { get; set; } = "";
        public int    ItemType { get; set; }   // 0 멀티샷 · 1 보호막 · 2 회복
        public int    Points   { get; set; }
    }

    /// <summary>점수판 — Board : "id,닉네임,점수|id,닉네임,점수"</summary>
    public class ScorePacket
    {
        public int    Type  { get; set; } = PacketType.SCORE;
        public string Board { get; set; } = "";
    }

    /// <summary>게임 시작 (중간에 들어온 사람에게도 보냄)</summary>
    public class RoundStartPacket
    {
        public int Type    { get; set; } = PacketType.ROUND_START;
        public int RoundNo { get; set; }
        public int Seconds { get; set; }   // 코어 디펜스는 시간 제한이 없어서 0
    }

    /// <summary>
    /// 게임 끝
    ///
    /// Board 형식 : "순위,닉네임,점수,처치,부활|..."
    /// Result     : "CLEAR" (마지막 웨이브까지 막음) · "FAIL" (코어 파괴 또는 전멸)
    /// </summary>
    public class RoundEndPacket
    {
        public int    Type      { get; set; } = PacketType.ROUND_END;
        public int    RoundNo   { get; set; }
        public string Board     { get; set; } = "";
        public int    NextInSec { get; set; }

        public string Result    { get; set; } = "";
        public int    Wave      { get; set; }
        public string Reason    { get; set; } = "";
    }

    /// <summary>[기말] 웨이브 시작 / 클리어</summary>
    public class WavePacket
    {
        public int  Type     { get; set; } = PacketType.WAVE;
        public int  Wave     { get; set; }
        public int  Total    { get; set; }   // 이번 웨이브 적 수
        public bool Cleared  { get; set; }   // true 면 클리어 알림
        public int  BreakSec { get; set; }   // 다음 웨이브까지
        public int  MaxWave  { get; set; }
    }

    /// <summary>
    /// [기말] 게임 안 사건 알림 (화면 왼쪽 위 알림줄)
    ///
    /// Kind : "kill" · "combo" · "down" · "revive" · "share" · "skill" · "core"
    /// </summary>
    public class EventPacket
    {
        public int    Type    { get; set; } = PacketType.EVENT;
        public string Kind    { get; set; } = "";
        public string Message { get; set; } = "";
    }

    /// <summary>[기말] 대기 · 카운트다운</summary>
    public class LobbyPacket
    {
        public int    Type    { get; set; } = PacketType.LOBBY;
        public int    Seconds { get; set; }
        public string Message { get; set; } = "";
    }
}
