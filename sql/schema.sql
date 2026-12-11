-- ════════════════════════════════════════════════════════════
--  코어 디펜스 — MySQL 준비
--
--  Workbench(또는 mysql 콘솔)에서 root 로 접속한 뒤
--  이 파일을 처음부터 끝까지 한 번 실행하세요.
--  다시 실행하면 처음 상태로 돌아갑니다 (기록이 지워집니다).
--
--  만드는 것
--    1. 데이터베이스 coredefense_game
--    2. 테이블 3개 : players · matches · match_results
--    3. 샘플 데이터 (랭킹이 비어 보이지 않게)
--    4. 게임 서버 전용 계정 cd_server   ← 서버는 root 를 쓰지 않습니다 (8주차)
--
--  배틀아레나(battlearena_game)에서 바뀐 것
--    players        + best_wave (최고 웨이브) · total_kills (누적 처치)
--    matches        + wave_reached · result (CLEAR / FAIL) · core_hp
--    match_results  coins · gems → role · kills · revives · shared (협동 기록)
--
--  ★ 7주차 설계 원칙 그대로
--    · 판 결과는 players ↔ matches 의 N:M → match_results 로 연결
--    · 랭킹 화면용 통계(best_score 등)는 players 에 같이 둠 (판 저장 트랜잭션에서 함께 갱신)
--    · 판 안의 사건(처치 · 부활 · 나눔)은 MySQL 이 아니라 MongoDB 판 로그에 (10주차)
-- ════════════════════════════════════════════════════════════

DROP DATABASE IF EXISTS coredefense_game;
CREATE DATABASE coredefense_game DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;
USE coredefense_game;


-- ── 1. 플레이어 ─────────────────────────────────────────────
CREATE TABLE players (
    id             INT          AUTO_INCREMENT PRIMARY KEY,
    nickname       VARCHAR(20)  NOT NULL UNIQUE,
    best_score     INT          NOT NULL DEFAULT 0,
    total_score    BIGINT       NOT NULL DEFAULT 0,
    best_wave      INT          NOT NULL DEFAULT 0,     -- [기말] 가장 멀리 간 웨이브
    total_kills    INT          NOT NULL DEFAULT 0,     -- [기말] 누적 처치
    games_played   INT          NOT NULL DEFAULT 0,
    created_at     DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    last_login_at  DATETIME     NULL,
    -- 랭킹 쿼리 ORDER BY best_score DESC, id 전용 인덱스 (9주차 — EXPLAIN 으로 filesort 없앰)
    INDEX idx_rank (best_score DESC, id)
);


-- ── 2. 게임(판) ─────────────────────────────────────────────
--   협동 게임이라 "팀 결과" 가 판에 붙습니다.
CREATE TABLE matches (
    id            BIGINT       AUTO_INCREMENT PRIMARY KEY,
    started_at    DATETIME     NOT NULL,
    ended_at      DATETIME     NULL,
    wave_reached  INT          NOT NULL DEFAULT 0,      -- [기말] 몇 웨이브까지 갔나
    result        VARCHAR(10)  NOT NULL DEFAULT 'FAIL', -- [기말] CLEAR · FAIL
    core_hp       INT          NOT NULL DEFAULT 0,      -- [기말] 끝났을 때 코어 체력
    CHECK (result IN ('CLEAR', 'FAIL'))
);


-- ── 3. 판 결과 (players ↔ matches 의 N:M) ──────────────────
CREATE TABLE match_results (
    match_id   BIGINT   NOT NULL,
    player_id  INT      NOT NULL,
    role       TINYINT  NOT NULL DEFAULT 0,     -- [기말] 0 탱커 · 1 딜러 · 2 힐러
    score      INT      NOT NULL,
    ranking    INT      NOT NULL,
    kills      INT      NOT NULL DEFAULT 0,     -- [기말] 처치 수
    revives    INT      NOT NULL DEFAULT 0,     -- [기말] 동료를 일으킨 횟수
    shared     INT      NOT NULL DEFAULT 0,     -- [기말] 아이템을 팀에 나눈 횟수
    PRIMARY KEY (match_id, player_id),
    FOREIGN KEY (match_id)  REFERENCES matches(id),
    FOREIGN KEY (player_id) REFERENCES players(id),
    CHECK (role BETWEEN 0 AND 2)
);


-- ── 4. 샘플 데이터 ─────────────────────────────────────────
INSERT INTO players (nickname, best_score, total_score, best_wave, total_kills, games_played, created_at, last_login_at) VALUES
    ('홍길동', 310, 520, 6, 41, 2, '2026-12-01 19:00:00', '2026-12-08 20:00:00'),
    ('김철수', 255, 390, 6, 30, 2, '2026-12-01 19:05:00', '2026-12-08 20:01:00'),
    ('이영희', 280, 280, 4, 18, 1, '2026-12-02 10:00:00', '2026-12-08 20:02:00'),
    ('박민수',   0,   0, 0,  0, 0, '2026-12-04 22:00:00', NULL);

INSERT INTO matches (started_at, ended_at, wave_reached, result, core_hp) VALUES
    ('2026-12-08 20:05:00', '2026-12-08 20:09:30', 4, 'FAIL', 0),
    ('2026-12-08 20:12:00', '2026-12-08 20:18:40', 6, 'FAIL', 0);

INSERT INTO match_results (match_id, player_id, role, score, ranking, kills, revives, shared) VALUES
    (1, 3, 2, 280, 1, 18, 3, 2),
    (1, 1, 0, 210, 2, 15, 1, 1),
    (1, 2, 1, 135, 3, 12, 0, 0),
    (2, 1, 0, 310, 1, 26, 2, 1),
    (2, 2, 1, 255, 2, 18, 1, 2);


-- ── 5. 게임 서버 전용 계정 ─────────────────────────────────
--   필요한 권한만 : SELECT · INSERT · UPDATE   (DELETE · DROP 없음)
--   → 서버 코드가 뚫려도 테이블을 지우거나 기록을 삭제할 수 없습니다.
--   비밀번호는 GameServer/dbsettings.json 과 같아야 합니다.
DROP USER IF EXISTS 'cd_server'@'localhost';
CREATE USER 'cd_server'@'localhost' IDENTIFIED BY 'cd-server-2026';
GRANT SELECT, INSERT, UPDATE ON coredefense_game.* TO 'cd_server'@'localhost';


-- ── 확인 ───────────────────────────────────────────────────
SHOW GRANTS FOR 'cd_server'@'localhost';
SELECT nickname, best_score, best_wave, games_played FROM players ORDER BY best_score DESC, id;

-- 검산 : players 의 통계가 match_results 와 맞는가 (7주차 검산 쿼리)
SELECT p.nickname, p.total_score, COALESCE(SUM(r.score), 0) AS sum_from_results,
       p.total_kills, COALESCE(SUM(r.kills), 0) AS kills_from_results
FROM players p LEFT JOIN match_results r ON r.player_id = p.id
GROUP BY p.id, p.nickname, p.total_score, p.total_kills;
