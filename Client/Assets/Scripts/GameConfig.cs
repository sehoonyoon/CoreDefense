using UnityEngine;

namespace CoreDefense
{
    /// <summary>
    /// 게임 전역 설정값
    ///
    /// ★ 서버(GameLoop)와 같아야 하는 값에는 표시를 해 두었습니다.
    ///   다르면 예측이 틀리거나 화면이 어긋납니다.
    /// </summary>
    public static class GameConfig
    {
        // ── 맵 (서버 GameLoop.MAP_W · MAP_H 와 같아야 함) ──
        public const int MAP_WIDTH  = 20;
        public const int MAP_HEIGHT = 12;

        // ── 코어 (서버 GameLoop.CORE_X · CORE_Y · CORE_SIZE 와 같아야 함) ──
        public const int CORE_X    = 9;
        public const int CORE_Y    = 5;
        public const int CORE_SIZE = 2;

        public const int MAX_PLAYERS = 4;

        // ── 이동 (서버 한 걸음 = 4틱 x 33.3ms = 133ms — 6주차) ──
        //   [기말] 서버보다 "아주 조금 느리게" 보냅니다 (0.132 → 0.14초).
        //   클라가 더 빠르면 서버 입력 줄에 조금씩 쌓여서 오래 할수록 조작이 밀립니다.
        //   조금 느리면 줄이 항상 비어 있어서 누르자마자 반영됩니다.
        public const float MOVE_COOLDOWN = 0.14f;

        /// <summary>아무 입력이 없어도 이 간격으로 MOVE|0|0 을 보냄 (서버가 UDP 주소를 알게 · 접속 유지)</summary>
        public const float KEEPALIVE_SEC = 1.0f;

        // ── 역할 색 (0 탱커 · 1 딜러 · 2 힐러) ──
        public static readonly Color[] RoleColors = {
            new Color(0.31f, 0.60f, 0.95f),  // 탱커 파랑
            new Color(0.98f, 0.40f, 0.40f),  // 딜러 빨강
            new Color(0.30f, 0.85f, 0.50f),  // 힐러 초록
        };
        public static readonly string[] RoleNames = { "탱커", "딜러", "힐러" };
        public static readonly string[] SkillNames = { "방벽", "난사", "치유" };

        // ── 적 색 (0 보통 · 1 돌격 · 2 거구) ──
        public static readonly Color[] EnemyColors = {
            new Color(0.95f, 0.45f, 0.25f),
            new Color(0.98f, 0.85f, 0.25f),
            new Color(0.70f, 0.35f, 0.90f),
        };
        public static readonly float[] EnemySizes = { 0.62f, 0.5f, 0.85f };

        // ── 파워업 색 (0 멀티샷 · 1 보호막 · 2 회복) ──
        public static readonly Color[] ItemColors = {
            new Color(1.00f, 0.60f, 0.15f),
            new Color(0.40f, 0.90f, 1.00f),
            new Color(0.45f, 1.00f, 0.55f),
        };
        public static readonly string[] ItemNames   = { "멀티샷", "보호막", "회복" };
        public static readonly string[] ItemLetters = { "M", "S", "H" };

        // ── 기타 색 ──
        public static readonly Color ColorBackground = new Color(0.08f, 0.09f, 0.16f);
        public static readonly Color ColorBoard      = new Color(0.10f, 0.12f, 0.22f);
        public static readonly Color ColorGrid       = new Color(0.17f, 0.20f, 0.33f);
        public static readonly Color ColorCore       = new Color(0.30f, 0.95f, 0.95f);
        public static readonly Color ColorBullet     = new Color(1.00f, 0.95f, 0.55f);
        public static readonly Color ColorDown       = new Color(0.45f, 0.45f, 0.50f);

        public static bool IsInside(int x, int y)
        {
            return x >= 0 && x < MAP_WIDTH && y >= 0 && y < MAP_HEIGHT;
        }

        /// <summary>코어 칸인가 — 서버 GameLoop.IsCore 와 같은 규칙 (예측용)</summary>
        public static bool IsCore(int x, int y)
        {
            return x >= CORE_X && x < CORE_X + CORE_SIZE && y >= CORE_Y && y < CORE_Y + CORE_SIZE;
        }
    }
}
