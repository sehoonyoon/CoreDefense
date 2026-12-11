using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MySqlConnector;

namespace CoreDefenseServer
{
    /// <summary>게임 결과 중 한 사람 몫 (match_results 한 줄)</summary>
    public class MatchEntry
    {
        public int    PlayerId { get; set; }   // ★ DB 의 players.id (접속 번호 PlayerId 가 아님)
        public string Nickname { get; set; } = "";
        public int    Role     { get; set; }   // [기말] 0 탱커 · 1 딜러 · 2 힐러
        public int    Score    { get; set; }
        public int    Ranking  { get; set; }

        // [기말] 배틀아레나의 코인 · 보석 자리에 협동 기록
        public int    Kills    { get; set; }   // 처치 수
        public int    Revives  { get; set; }   // 동료를 일으킨 횟수
        public int    Shared   { get; set; }   // 아이템을 팀에 나눈 횟수
    }

    /// <summary>게임 하나 (matches 한 줄 + match_results 여러 줄)</summary>
    public class MatchRecord
    {
        public int              RoundNo     { get; set; }
        public DateTime         StartedAt   { get; set; }
        public DateTime         EndedAt     { get; set; }

        // [기말] 협동 게임은 "팀 결과" 가 따로 있습니다
        public int              WaveReached { get; set; }   // 몇 웨이브까지 갔나
        public string           Result      { get; set; } = "";   // CLEAR · FAIL
        public int              CoreHp      { get; set; }   // 끝났을 때 코어 체력

        public List<MatchEntry> Entries     { get; set; } = new List<MatchEntry>();

        /// <summary>[10주차] 게임 안에서 일어난 일 (MongoDB 판 로그로 저장. MySQL 에는 안 넣음)</summary>
        public List<RoundEvent> Events      { get; set; } = new List<RoundEvent>();
    }

    /// <summary>
    /// [10주차] 게임 안에서 일어난 일 하나
    ///
    ///   종류마다 필요한 칸이 다릅니다. ([기말] 종류가 많이 늘었습니다)
    ///     kill   : 누가 · 어떤 적 · 몇 점 · 어디서
    ///     combo  : 누구들(+) · 어떤 적 · 보너스
    ///     down   : 누가 · 어디서 · 어떤 적에게
    ///     revive : 누가 · 누구를(target)
    ///     share  : 누가 · 무엇을 · 몇 명에게
    ///     wave   : 몇 웨이브
    ///   안 쓰는 칸은 null — MongoDB 문서에는 아예 안 들어갑니다(BsonIgnoreIfNull).
    ///   MySQL 이라면 칸을 전부 만들어 두고 NULL 로 채우거나, 종류마다 테이블을 나눠야 합니다.
    ///   → 이게 판 로그를 MongoDB 에 두는 이유입니다.
    /// </summary>
    public class RoundEvent
    {
        public double  T      { get; set; }          // 게임 시작부터 몇 초
        public string  Type   { get; set; } = "";
        public string  Who    { get; set; } = "";
        public string? Item   { get; set; }
        public int?    Points { get; set; }
        public int?    X      { get; set; }
        public int?    Y      { get; set; }
        public int?    Score  { get; set; }
        public int?    Wave   { get; set; }          // [기말]
        public string? Target { get; set; }          // [기말] 부활 대상
        public string? Enemy  { get; set; }          // [기말] 적 종류
    }

    /// <summary>
    /// ═══════════════════════════════════════════════
    ///  판 결과 저장
    ///
    ///  한 판을 저장하려면 세 종류의 SQL 이 필요합니다.
    ///
    ///    ① INSERT INTO matches ...         새 판 번호를 받는다
    ///    ② INSERT INTO match_results ...   참가자 수만큼
    ///    ③ UPDATE players SET 통계 ...      참가자 수만큼
    ///
    ///  ②에서 실패하면? ①만 남은 "반쪽 판" 이 생기고,
    ///  ③에서 실패하면? 기록과 통계가 어긋납니다. (7주차 검산 쿼리에 걸림)
    ///
    ///  그래서 셋을 트랜잭션 하나로 묶습니다. 전부 되거나, 전부 안 되거나.
    /// ═══════════════════════════════════════════════
    /// </summary>
    public static class MatchRepository
    {
        /// <summary>판 하나를 저장하고 새 판 번호(matches.id)를 돌려줍니다</summary>
        public static async Task<long> SaveAsync(MatchRecord match)
        {
            // ═══════════════════════════════════════
            // [8주차 TODO 5 · 완성] 트랜잭션으로 판 저장
            //
            //   SQL                      C#
            //   ─────────────────────    ─────────────────────────────────────
            //   START TRANSACTION;       await using var tx = await conn.BeginTransactionAsync();
            //   (각 SQL)                 new MySqlCommand(sql, conn, tx)   ← tx 를 꼭 넘기세요
            //   COMMIT;                  await tx.CommitAsync();
            //   ROLLBACK;                await tx.RollbackAsync();   (catch 안에서)
            //
            //   ① INSERT INTO matches (started_at, ended_at) VALUES (@start, @end)
            //        → long matchId = cmd.LastInsertedId;
            //
            //   ② foreach (var e in match.Entries)
            //        INSERT INTO match_results (match_id, player_id, score, ranking, coins, gems)
            //        VALUES (@m, @p, @s, @r, @c, @g)
            //
            //   ③   UPDATE players SET
            //          total_score  = total_score + @s,
            //          best_score   = GREATEST(best_score, @s),
            //          games_played = games_played + 1
            //        WHERE id = @p
            //
            //   catch 에서 RollbackAsync 를 부른 뒤 throw; 로 에러를 다시 던지세요.
            //   (저장 큐가 "실패했다" 를 알아야 다시 시도할 수 있습니다)
            // ═══════════════════════════════════════
            await using MySqlConnection conn = await Db.OpenAsync();
            await using MySqlTransaction tx = await conn.BeginTransactionAsync();

            try
            {
                // ① 판
                await using var insertMatch = new MySqlCommand(
                    "INSERT INTO matches (started_at, ended_at, wave_reached, result, core_hp) " +
                    "VALUES (@start, @end, @wave, @result, @core)", conn, tx);
                insertMatch.Parameters.AddWithValue("@start",  match.StartedAt);
                insertMatch.Parameters.AddWithValue("@end",    match.EndedAt);
                insertMatch.Parameters.AddWithValue("@wave",   match.WaveReached);
                insertMatch.Parameters.AddWithValue("@result", match.Result);
                insertMatch.Parameters.AddWithValue("@core",   match.CoreHp);
                await insertMatch.ExecuteNonQueryAsync();

                long matchId = insertMatch.LastInsertedId;

                foreach (MatchEntry e in match.Entries)
                {
                    // ② 결과 한 줄
                    await using var insertResult = new MySqlCommand(
                        "INSERT INTO match_results (match_id, player_id, role, score, ranking, kills, revives, shared) " +
                        "VALUES (@m, @p, @role, @s, @r, @k, @rv, @sh)", conn, tx);
                    insertResult.Parameters.AddWithValue("@m",    matchId);
                    insertResult.Parameters.AddWithValue("@p",    e.PlayerId);
                    insertResult.Parameters.AddWithValue("@role", e.Role);
                    insertResult.Parameters.AddWithValue("@s",    e.Score);
                    insertResult.Parameters.AddWithValue("@r",    e.Ranking);
                    insertResult.Parameters.AddWithValue("@k",    e.Kills);
                    insertResult.Parameters.AddWithValue("@rv",   e.Revives);
                    insertResult.Parameters.AddWithValue("@sh",   e.Shared);
                    await insertResult.ExecuteNonQueryAsync();

                    // ③ 통계
                    await using var updatePlayer = new MySqlCommand(
                        "UPDATE players SET " +
                        "  total_score  = total_score + @s, " +
                        "  best_score   = GREATEST(best_score, @s), " +
                        "  best_wave    = GREATEST(best_wave, @w), " +       // [기말]
                        "  total_kills  = total_kills + @k, " +              // [기말]
                        "  games_played = games_played + 1 " +
                        "WHERE id = @p", conn, tx);
                    updatePlayer.Parameters.AddWithValue("@s", e.Score);
                    updatePlayer.Parameters.AddWithValue("@w", match.WaveReached);
                    updatePlayer.Parameters.AddWithValue("@k", e.Kills);
                    updatePlayer.Parameters.AddWithValue("@p", e.PlayerId);
                    await updatePlayer.ExecuteNonQueryAsync();
                }

                await tx.CommitAsync();
                return matchId;
            }
            catch
            {
                await tx.RollbackAsync();
                throw;      // 저장 큐에 실패를 알립니다
            }
        }
    }
}
