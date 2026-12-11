using UnityEngine;

namespace CoreDefense
{
    /// <summary>
    /// 플레이어 한 명의 상태 — 서버 STATE 한 줄을 그대로 담습니다
    ///
    ///   STATE|AckSeq|id,닉,x,y,hp,maxHp,역할,쓰러짐,아이템,보호막,멀티샷,부활진행,바라보는X,바라보는Y,스킬대기|...
    ///
    /// ★ 클라이언트는 이 값을 "보여주기만" 합니다. 체력 · 쓰러짐 · 아이템은 서버만 바꿉니다.
    ///   예외는 내 위치(X, Y) 하나 — 예측으로 먼저 움직이고 서버 값으로 맞춥니다. (6주차)
    /// </summary>
    public class PlayerState
    {
        public int    PlayerId;
        public string Nickname = "";
        public int    X;
        public int    Y;
        public int    Hp;
        public int    MaxHp = 1;
        public int    Role;
        public bool   Down;
        public int    Item = -1;     // -1 빈손 · 0 멀티샷 · 1 보호막 · 2 회복
        public int    ShieldSec;
        public int    MultiSec;
        public int    RevivePct;
        public int    FaceX;
        public int    FaceY = 1;
        public int    SkillSec;
        public int    Score;

        public Vector3 WorldPosition => GridToWorld(X, Y);

        /// <summary>격자 좌표 → 월드 좌표 (맵 중앙 정렬)</summary>
        public static Vector3 GridToWorld(float x, float y)
        {
            float offsetX = (GameConfig.MAP_WIDTH  - 1) * 0.5f;
            float offsetY = (GameConfig.MAP_HEIGHT - 1) * 0.5f;
            return new Vector3(x - offsetX, y - offsetY, 0f);
        }

        /// <summary>STATE 의 한 사람 몫 (쉼표로 나눈 15칸)을 읽습니다. 모자라면 false</summary>
        public static bool TryParse(string[] f, out PlayerState p)
        {
            p = null;
            if (f.Length < 15) return false;

            var s = new PlayerState();
            if (!int.TryParse(f[0], out s.PlayerId)) return false;
            s.Nickname = f[1];
            int.TryParse(f[2],  out s.X);
            int.TryParse(f[3],  out s.Y);
            int.TryParse(f[4],  out s.Hp);
            int.TryParse(f[5],  out s.MaxHp);
            int.TryParse(f[6],  out s.Role);
            s.Down = f[7] == "1";
            int.TryParse(f[8],  out s.Item);
            int.TryParse(f[9],  out s.ShieldSec);
            int.TryParse(f[10], out s.MultiSec);
            int.TryParse(f[11], out s.RevivePct);
            int.TryParse(f[12], out s.FaceX);
            int.TryParse(f[13], out s.FaceY);
            int.TryParse(f[14], out s.SkillSec);
            if (s.MaxHp <= 0) s.MaxHp = 1;
            s.Role = Mathf.Clamp(s.Role, 0, 2);

            p = s;
            return true;
        }
    }

    /// <summary>적 하나 — ENEMIES|id,x,y,종류,hp,maxHp|...</summary>
    public class EnemyState
    {
        public int Id;
        public int X;
        public int Y;
        public int Type;     // 0 보통 · 1 돌격 · 2 거구
        public int Hp;
        public int MaxHp = 1;
    }

    /// <summary>바닥의 파워업 — ITEMS|id,x,y,종류|...</summary>
    public class ItemState
    {
        public int ItemId;
        public int X;
        public int Y;
        public int Type;     // 0 멀티샷 · 1 보호막 · 2 회복
    }

    /// <summary>게임 전체 상태 — WORLD|코어hp|코어maxHp|웨이브|단계|남은적|남은초</summary>
    public class WorldState
    {
        public int CoreHp;
        public int CoreMaxHp = 1;
        public int Wave;
        public int Phase;          // 0 대기 · 1 카운트다운 · 2 진행 · 3 휴식 · 4 결과
        public int EnemiesLeft;
        public int RemainSec;
    }
}
