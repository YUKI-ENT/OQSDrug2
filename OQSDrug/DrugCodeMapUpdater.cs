using System;
using System.Data.Common;
using System.Diagnostics;
using System.Threading.Tasks;
using Npgsql;

namespace OQSDrug
{
    internal static class DrugCodeMapUpdater
    {
        internal static async Task EnsureAsync(NpgsqlConnection connection)
        {
            // 通常起動時には既存テーブルに ALTER の排他ロックを取らない。
            using (var cmd = new NpgsqlCommand(@"
                CREATE TABLE IF NOT EXISTS public.drug_code_map (
                    drugc varchar(64) PRIMARY KEY, yj_code varchar(32) NOT NULL,
                    yj7 varchar(7), drugn text, is_generic boolean, price numeric,
                    updated_at timestamp DEFAULT CURRENT_TIMESTAMP
                );
                DO $schema$
                BEGIN
                    IF (SELECT count(*) FROM pg_catalog.pg_attribute
                        WHERE attrelid = 'public.drug_code_map'::regclass
                          AND attname IN ('is_generic', 'price') AND NOT attisdropped) < 2 THEN
                        ALTER TABLE public.drug_code_map
                            ADD COLUMN IF NOT EXISTS is_generic boolean,
                            ADD COLUMN IF NOT EXISTS price numeric;
                    END IF;
                END $schema$;
                CREATE INDEX IF NOT EXISTS idx_drug_code_map_yj ON public.drug_code_map(yj_code);
                CREATE INDEX IF NOT EXISTS idx_drug_code_map_yj7 ON public.drug_code_map(yj7);", connection))
                await cmd.ExecuteNonQueryAsync();
        }

        internal static async Task<string> ReplaceAsync(NpgsqlConnection connection, DbDataReader r,
            DateTime version, Func<int, Task> progress)
        {
            var timer = Stopwatch.StartNew();
            var nowUns = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified);
            int count = 0;
            using (var tx = connection.BeginTransaction())
            using (var cmd = new NpgsqlCommand("", connection, tx))
            {
                // 別端末の更新と直列化し、既存VIEWからの通常のSELECTは許可する。
                cmd.CommandText = "LOCK TABLE public.drug_code_map IN SHARE ROW EXCLUSIVE MODE";
                await cmd.ExecuteNonQueryAsync();
                long lockMs = timer.ElapsedMilliseconds;

                cmd.CommandText = "DELETE FROM public.drug_code_map";
                int deleted = await cmd.ExecuteNonQueryAsync();
                long deleteEnd = timer.ElapsedMilliseconds;

                using (var writer = connection.BeginBinaryImport(@"
                    COPY public.drug_code_map
                    (drugc, yj_code, yj7, drugn, is_generic, price, updated_at)
                    FROM STDIN (FORMAT BINARY)"))
                {
                    while (await r.ReadAsync())
                    {
                        string recept = CommonFunctions.NormalizeDrugCode(r["ReceptCode"]?.ToString());
                        string yj = r["MedisCode"]?.ToString() ?? "";
                        string yj7 = (yj.Length >= 7) ? yj.Substring(0, 7) : yj;
                        string drugn = r["drugn"]?.ToString() ?? "";

                        // 後発品列（Byte）: 0=先発, 1=後発 と仮定
                        bool? isGeneric = null;
                        if (r["IsGenericByte"] != DBNull.Value)
                        {
                            byte b = Convert.ToByte(r["IsGenericByte"]);
                            isGeneric = (b != 0); // 1=後発, 0=先発
                        }

                        decimal? price = null;
                        if (r["Price"] != DBNull.Value)
                        {
                            double d = Convert.ToDouble(r["Price"]);
                            price = Convert.ToDecimal(d);
                        }

                        writer.StartRow();
                        writer.Write(recept, NpgsqlTypes.NpgsqlDbType.Varchar);
                        writer.Write(yj, NpgsqlTypes.NpgsqlDbType.Varchar);
                        writer.Write(yj7, NpgsqlTypes.NpgsqlDbType.Varchar);
                        writer.Write(drugn, NpgsqlTypes.NpgsqlDbType.Text);
                        writer.Write(isGeneric.HasValue ? (object)isGeneric.Value : DBNull.Value, NpgsqlTypes.NpgsqlDbType.Boolean);
                        writer.Write(price.HasValue ? (object)price.Value : DBNull.Value, NpgsqlTypes.NpgsqlDbType.Numeric);
                        writer.Write(nowUns, NpgsqlTypes.NpgsqlDbType.Timestamp);

                        if (++count % 5000 == 0)
                            await progress(count);
                    }
                    if (count == 0)
                        throw new InvalidOperationException("薬剤マスタが0件のため更新を中止しました。");
                    writer.Complete();
                }
                long copyEnd = timer.ElapsedMilliseconds;

                cmd.CommandText = @"INSERT INTO public.drug_code_map_version (id, source_version)
                    VALUES (1, @v) ON CONFLICT (id) DO UPDATE SET source_version = EXCLUDED.source_version";
                cmd.Parameters.AddWithValue("v", version);
                await cmd.ExecuteNonQueryAsync();
                tx.Commit();
                return $"drug_code_map 更新完了 合計 {timer.ElapsedMilliseconds} ms、ロック待ち等 {lockMs} ms、"
                    + $"DELETE {deleted}件 {deleteEnd - lockMs} ms、COPY（読込・索引更新含む）{count}件 {copyEnd - deleteEnd} ms";
            }
        }
    }
}
