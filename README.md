# 코어 디펜스 (Core Defense) — 기말 프로젝트

게임 서버 프로그래밍 · 기말고사 대체 과제
22220568 윤세훈

**GitHub** : https://github.com/sehoonyoon/CoreDefense

---

## 1. 어떤 게임인가

2~4명이 함께 맵 가운데의 **코어**를 지키는 **협동 탑다운 슈터**입니다. 팀 기획서의 내용을 그대로 옮겼습니다.

| 항목 | 내용 |
|---|---|
| 장르 | 탑다운 슈팅 (격자 20 x 12) |
| 인원 | 2~4명 (혼자도 가능) |
| 목표 | 웨이브 10개를 막으면 클리어. 코어가 부서지거나 전원이 쓰러지면 실패 |
| 동료 부활 | 쓰러진 동료 옆(1칸)에 2초 서 있으면 일으킴 (+20점) |
| 협동 콤보 | 두 명 이상이 때린 적을 잡으면 때린 사람 전원 +5점, 아이템을 반드시 떨어뜨림 |
| 자원 공유 | 주운 파워업을 **1 나만** (효과 큼) 또는 **2 팀 전체** (한 사람 몫은 절반, 나눈 사람 +10점) |
| 역할 분화 | 탱커 (체력 12 · 공격력 2 · 스킬 방벽) / 딜러 (체력 6 · 연사 빠름 · 스킬 난사) / 힐러 (체력 8 · 스킬 치유 + 근처 쓰러진 동료 즉시 부활) |
| 파워업 | 멀티샷 (3방향 발사) · 보호막 (피해 무시) · 회복 |
| 적 | 보통 · 돌격 (빠름) · 거구 (느리고 단단함, 아이템 꼭 떨굼). 4칸 안의 플레이어를 쫓고, 없으면 코어로 감 |

### 조작 (클라이언트)

| 키 | 동작 |
|---|---|
| 방향키 / WASD | 이동 (마지막으로 움직인 쪽을 바라봄) |
| Space | 바라보는 쪽으로 사격 (누르고 있으면 연사) |
| Q | 역할 스킬 |
| 1 / 2 | 들고 있는 아이템 사용 — 1 나만 · 2 팀 전체 |
| T | 역할 바꾸기 (다시 접속) |
| R | 다시 접속 · P 예측 끄기/켜기 · ESC 종료 |

---

## 2. 폴더 구성

```
CoreDefense.sln
├─ GameServer/        서버 (.NET 8 콘솔) — 수업의 BattleArenaServer(10주차)를 바꾼 것
│  ├─ GameServer.cs        접속 · 세션 · 콘솔 명령 · 역할 배정
│  ├─ ClientSession.cs     로그인 · 패킷 받기 (USE_ITEM · SKILL · CHAT)
│  ├─ GameLoop.cs          ★ 틱 루프 — 적 · 총알 · 명중 · 부활 · 웨이브 · 승패
│  ├─ UdpServer.cs         UDP 입력 받기 (MOVE|id|seq|dx|dy|fire)
│  ├─ Packets.cs           패킷 정의
│  ├─ Db/                  MySQL (로그인 · 판 저장 트랜잭션 · 저장 큐 · 랭킹)
│  ├─ Cache/               Redis (랭킹 Sorted Set)
│  ├─ Mongo/               MongoDB (판 로그)
│  └─ dbsettings.json      DB 접속 정보 (localhost) — GitHub 에는 없고 압축 파일에만 있음
├─ BotClient/         콘솔 봇 — Unity 없이 서버를 시험하거나 혼자서 팀원을 채울 때
├─ Client/            Unity 6.3 LTS (6000.3.26f1) 클라이언트 프로젝트
│  └─ Assets/Scripts/      GameManager · NetworkClient · UdpNetworkClient · …
├─ Build/Windows/     클라이언트 실행 파일 (CoreDefense.exe) — 압축 파일에만 있음
├─ 1_server.bat · 2_clients.bat · 3_bots.bat   Windows 실행용
├─ sql/schema.sql     MySQL 테이블 · 서버 계정 · 샘플 데이터
├─ README.md
└─ prompts.md         AI 프롬프트 기록
```

---

## 3. 실행 순서

> **먼저 zip 을 "압축 풀기" 한 뒤 풀린 폴더에서 실행해 주세요.** zip 안에서 바로 열면 "파일을 찾을 수 없음" 오류가 납니다.
> 압축 풀기 전에 zip 우클릭 → 속성 → "차단 해제" 를 체크하면 "게시자를 확인할 수 없습니다" 보안 창이 뜨지 않습니다.
>
> **Windows 에서 빠르게** — DB 3개를 켜고 `sql/schema.sql` 을 실행한 뒤
> `1_server.bat` (서버) → `2_clients.bat` (클라이언트 2개, 1280x720 창 두 개) → 필요하면 `3_bots.bat` (봇 팀원 2명)
> 클라이언트는 `Build/Windows/CoreDefense.exe` 입니다. Unity 없이 바로 실행됩니다.
> 처음 실행 시 "Windows의 PC 보호" 창이 뜨면 추가 정보 → 실행, 방화벽 창이 뜨면 허용을 눌러 주세요.

### 3-1. DB 켜기 (전부 localhost)

| DB | 주소 |
|---|---|
| MySQL | `localhost:3306` |
| Redis | `127.0.0.1:6379` |
| MongoDB | `127.0.0.1:27017` |

### 3-2. MySQL 준비

Workbench(또는 `mysql -u root -p`)에서 **`sql/schema.sql`** 을 처음부터 끝까지 실행합니다.

- DB 이름 : `coredefense_game`
- 테이블 : `players` · `matches` · `match_results`
- 서버 전용 계정 : `cd_server` / `cd-server-2026` (SELECT · INSERT · UPDATE 만 — DELETE · DROP 없음)

MongoDB 의 DB(`coredefense`) · 컬렉션(`match_logs`) · 인덱스는 서버가 처음 켜질 때 자동으로 만듭니다. Redis 랭킹은 서버가 켜질 때 MySQL 에서 채웁니다.

### 3-3. 서버 실행

`CoreDefense.sln` 을 열어 **CoreDefenseServer** 를 실행합니다. (또는 `dotnet run --project GameServer`)

- .NET 8 SDK 이상이 필요합니다. 대상은 .NET 8 이고, 8 이 없고 9 · 10 만 있는 PC 에서도 그대로 실행됩니다 (`RollForward`).

- 접속 정보는 `GameServer/dbsettings.json` 에서 읽습니다. (수업 방식 · 빌드할 때 실행 폴더로 복사됨)
- 파일이 없어도 위 localhost 기본값으로 접속을 시도합니다.
- DB 가 꺼져 있어도 서버는 뜹니다. 게임은 되고 저장 · 랭킹 · 로그만 빠집니다.

시작하면 이렇게 나와야 합니다.

```
[DB] 연결 성공 — MySQL 8.x
[Redis] 연결 성공 — PING 0.3ms
[Mongo] 연결 성공 — coredefense
[TCP] 포트 7777번에서 접속을 기다립니다...
[UDP] 포트 7778번에서 조작을 기다립니다
```

### 3-4. 클라이언트 2개 접속

**Unity** 로 `Client` 폴더를 열고 Play 를 누릅니다. 씬에 아무것도 없어도 `Bootstrap` 이 게임을 만듭니다.
두 번째 클라이언트는 다음 중 하나로 띄웁니다.

- **빌드한 실행 파일** — `File → Build And Run` 후 `-nick 이름 -role healer` 처럼 인자를 줄 수 있습니다. (역할 : `tank` · `dealer` · `healer`)
- **봇** — `dotnet run --project BotClient` (봇 2명) · `dotnet run --project BotClient -- 3` (3명)
  - 봇은 그 콘솔 창이 켜져 있는 동안만 참가합니다. 서버를 다시 켜면 봇도 다시 실행하세요. (봇도 사람과 똑같은 패킷만 보냅니다)

한 명이 들어오면 5초 카운트다운 뒤 웨이브 1이 시작됩니다. 끝나면 결과 화면 8초 뒤 다음 게임이 시작됩니다.

### 3-5. 서버 콘솔 명령

| 명령 | 내용 |
|---|---|
| `who` | 접속자 · 역할 · 체력 · 점수 |
| `rank` | 랭킹 TOP 10 (Redis) |
| `rankdb` | 랭킹 TOP 10 (MySQL, 비교용) |
| `rebuild` | Redis 랭킹을 MySQL 로 다시 채우기 |
| `log 닉네임` | 그 사람의 최근 게임 5개 (MongoDB) |
| `replay 판번호` | 그 게임에서 일어난 일을 시간순으로 (MongoDB · 판번호 = `matches.id`) |

---

## 4. 강의에서 배운 내용 — 어디에 썼나

| # | 배운 내용 | 이 게임에서 | 파일 |
|---|---|---|---|
| 1 | TCP 서버 · 길이 머리말 패킷 · async 다중 접속 | 로그인 · 역할 배정 · 채팅 · 아이템 사용 · 스킬 · 웨이브/결과 알림 | `GameServer.cs` (AcceptAsync 루프) · `ClientSession.cs` · `PacketHelper.cs` |
| 2 | UDP 위치 동기화 · 보간 | 이동 · 사격 입력은 UDP `MOVE`, 플레이어 · 적 · 총알 · 아이템 · 코어 상태는 매 틱 UDP 로. 클라는 보간으로 부드럽게 | `UdpServer.cs` · `GameLoop.BroadcastAsync` · 클라 `UdpNetworkClient.cs` · `GameManager.Interpolate` |
| 3 | 서버 권위 · 틱 루프 · 치팅 방어 · 클라 예측 | 명중 · 체력 · 부활 · 아이템 효과 · 스킬 쿨타임 · 점수 · 승패를 전부 서버 틱이 판정. 클라는 "가고 싶다 · 쏘고 싶다" 만 보냄. 내 이동은 예측 후 `AckSeq` 로 보정 | `GameLoop.cs` 전체 · 클라 `GameManager.ReconcileLocal` |
| 4 | MySQL 설계 · C# 연동 · 트랜잭션 · 저장 큐 | 계정(로그인 = 찾기 → 없으면 가입), 게임 결과(웨이브 · 결과 · 처치 · 부활 · 나눔)를 트랜잭션 하나로 저장. 틱 안에서 기다리지 않도록 저장 큐 | `Db/PlayerRepository.cs` · `Db/MatchRepository.cs` · `Db/SaveQueue.cs` · `sql/schema.sql` |
| 5 | Redis 랭킹 (Sorted Set) · 캐시 | 개인 최고 점수 랭킹. 로그인 인사에 전체 순위, 게임 끝나면 본인에게 순위 알림. Redis 가 죽으면 MySQL 로 대신 | `Cache/RankingCache.cs` · `Db/SaveQueue.UpdateRankingAsync` |
| 6 | MongoDB 판 로그 · 문서 저장 | 게임 안의 사건(처치 · 협동 콤보 · 쓰러짐 · 부활 · 아이템 나눔 · 스킬 · 웨이브)을 문서 하나로. `replay` 로 다시 보기, 로그인 인사에 지난 게임 기록 | `Mongo/MatchLog.cs` · `Mongo/MatchLogRepository.cs` · `GameLoop.AddEvent` |

### 서버 권위 — 클라이언트를 믿지 않는 곳

| 클라가 할 수 있는 거짓말 | 서버가 막는 방법 |
|---|---|
| 순간이동 (좌표 조작) | 좌표를 받지 않음. 방향(-1·0·1)만 받고 서버가 계산 (6주차) |
| 속도핵 (MOVE 를 초당 수백 번) | 사람별 입력 줄 + 걸음 쿨타임 4틱 + 줄 상한 5개 (6주차) |
| 연사핵 (사격 요청을 계속) | 역할별 연사 쿨타임을 서버가 셈 (`NextFireTick`) |
| "맞혔다" 고 보내기 | 그런 패킷이 없음. 총알을 서버가 만들고 한 칸씩 움직이며 명중 판정 |
| 무적 · 체력 조작 | 체력 · 보호막 · 쓰러짐은 서버 값만. 클라는 그리기만 |
| 스킬 · 아이템 남용 | 스킬 쿨타임 · 아이템 소지 여부를 서버가 확인. 효과도 서버가 적용 |
| 남의 ID 로 입력 보내기 | 첫 UDP 주소로 고정, 다른 주소면 거부 (5주차) |
| 점수 조작 | 점수는 서버만 셈. 판 결과도 서버가 저장 (8주차) |
| SQL 인젝션 (닉네임) | 파라미터 쿼리 · 닉네임 길이 검사 (8주차) |

### 동시성 — lock 없이

TCP 로 오는 아이템 · 스킬 · 입장 · 퇴장도 UDP 입력처럼 **큐에 넣기만** 하고 (`GameLoop.Enqueue`), 실제 처리는 틱 루프가 혼자 합니다. 수신 쓰레드가 체력을 직접 바꾸는 순간 틱 루프와 같은 값을 동시에 건드리게 되기 때문입니다. 그래서 게임 상태에 `lock` 이 하나도 없습니다.

### 재접속

게임 중에 끊긴 사람의 점수 · 처치 수를 DB id 로 보관합니다 (`GameLoop._stash`). 같은 게임 안에 같은 닉네임으로 다시 들어오면 기록을 돌려주고 (`[복귀]`), 끝내 안 돌아오면 그 기록으로 DB 에 저장합니다. 게임이 이미 끝났으면 새 사람처럼 다음 게임을 기다립니다.

---

## 5. 패킷

**TCP** — `[길이 4바이트][JSON]`

| 번호 | 방향 | 이름 | 내용 |
|---|---|---|---|
| 1 | C→S | LOGIN | 닉네임 · 원하는 역할 |
| 2 | C→S | CHAT | 팀 채팅 |
| 5 | C→S | USE_ITEM | Share (false 나만 · true 팀) |
| 6 | C→S | SKILL | 역할 스킬 |
| 11 | S→C | WELCOME | 접속 번호 · 역할 · 인사 (최고 기록 · 전체 순위 · 지난 게임) |
| 12 | S→C | CHAT_ECHO | 채팅 · 랭킹 알림 |
| 20 / 21 | S→C | PLAYER_IN / OUT | 입장 · 퇴장 |
| 30 | S→C | TAKEN | 아이템 주움 |
| 31 | S→C | SCORE | 점수판 |
| 40 / 41 | S→C | ROUND_START / END | 게임 시작 · 끝 (CLEAR/FAIL · 웨이브 · 순위) |
| 42 | S→C | WAVE | 웨이브 시작 · 클리어 |
| 43 | S→C | EVENT | 콤보 · 쓰러짐 · 부활 · 나눔 · 스킬 · 코어 위험 |
| 44 | S→C | LOBBY | 대기 · 카운트다운 |

**UDP** — 문자열

```
C→S  MOVE|id|seq|dx|dy|fire
S→C  STATE|ackSeq|id,닉,x,y,hp,maxHp,역할,쓰러짐,아이템,보호막초,멀티샷초,부활%,바라보는x,바라보는y,스킬대기초|...
     ENEMIES|id,x,y,종류,hp,maxHp|...
     BULLETS|x,y|...
     ITEMS|id,x,y,종류|...
     WORLD|코어hp|코어maxHp|웨이브|단계|남은적|남은초
```

---

## 6. 수업 코드에서 무엇을 바꿨나

| 배틀아레나 (10주차) | 코어 디펜스 |
|---|---|
| 보석 · 코인 줍기 경쟁 | 웨이브 방어 협동 |
| 60초 시간제 판 | 웨이브 10개 · 코어 파괴/전멸 시 끝 |
| 아이템 = 점수 | 아이템 = 파워업 (들고 있다가 나만 / 팀에 나눔) |
| `match_results.coins · gems` | `role · kills · revives · shared` |
| 판 로그 사건 `pickup · lead` | `kill · combo · down · revive · share · skill · wave …` |
| 클라 v5 (보석 대전 화면) | 적 · 총알 · 코어 · 체력바 · 부활 진행 · 팀 현황 |
| TestClient (조작용 콘솔) | BotClient (자동으로 싸우는 봇) |

TCP/UDP 뼈대 · 입력 검증 · 걸음 쿨타임 · 예측/보정 · 저장 큐 · Redis/MongoDB 연결과 실패 처리는 수업 코드를 그대로 썼습니다.

### 측정해서 고친 것 — 오래 할수록 조작이 밀리던 문제

수업 코드의 틱 루프는 매 틱 `Task.Delay(33)` 을 합니다. Delay 는 "최소 33ms" 라서 실제로는 조금씩 더 쉽니다.
맥에서 서버 통계를 보니 57초에 1649틱 — **초당 29틱**, 한 걸음(4틱)이 138ms 였습니다.
클라는 132ms 마다 입력을 보내니 서버가 조금씩 못 따라가서 사람별 입력 줄이 차고, 게임을 오래 할수록 키 반응이 늦어졌습니다 (줄 상한 5개 = 최대 약 0.7초).

- 서버 : "33ms 쉬기" → "다음 틱 시각까지 쉬기" (Stopwatch 기준) — 24초에 720틱, 정확히 초당 30틱 (`GameLoop.RunAsync`)
- 클라 : 입력 간격 0.132초 → 0.14초, 서버 한 걸음(133ms)보다 아주 조금 느리게 (`GameConfig.MOVE_COOLDOWN`)
  → 입력 줄이 쌓이지 않아 폐기 0개
