using System;
using System.Data;
using System.Threading.Tasks;
using Npgsql;
using OQSDrug;

internal static class DrugCodeMapTests
{
    static object Sql(NpgsqlConnection c, string sql)
    {
        using (var cmd = new NpgsqlCommand(sql, c)) return cmd.ExecuteScalar();
    }

    static void Check(bool ok)
    {
        if (!ok) throw new Exception("Unexpected drug code map state");
    }

    static async Task Main(string[] args)
    {
        var cs = $"Host=127.0.0.1;Port={int.Parse(args[0])};Database=postgres;Username=oqs_map_test;Password={Console.ReadLine()};Command Timeout=3;Pooling=false";
        using (var c = new NpgsqlConnection(cs))
        using (var other = new NpgsqlConnection(cs))
        {
            c.Open();
            other.Open();
            await DrugCodeMapUpdater.EnsureAsync(c);
            // Simulate older installations and verify an existing dependent view survives.
            Sql(c, @"CREATE TABLE drug_code_map_version(id integer PRIMARY KEY, source_version timestamp NOT NULL);
                     ALTER TABLE drug_code_map DROP COLUMN price, DROP COLUMN is_generic;
                     INSERT INTO drug_code_map(drugc,yj_code) VALUES ('old','old');
                     CREATE VIEW test_map AS SELECT drugc FROM drug_code_map");
            var index = Sql(c, "SELECT 'idx_drug_code_map_yj'::regclass::oid");
            await DrugCodeMapUpdater.EnsureAsync(c);
            await DrugCodeMapUpdater.EnsureAsync(c);
            var t = new DataTable();
            foreach (var name in new[] {"ReceptCode","MedisCode","drugn","IsGenericByte","Price"})
                t.Columns.Add(name, typeof(object));
            for (int i=0; i<30000; i++)
                t.Rows.Add(i + ".0", "123456789012", "テスト", i == 0 ? DBNull.Value : (object)1, 3.5);
            var version = new DateTime(2026, 1, 1);
            using (var r = t.CreateDataReader())
                Console.WriteLine(await DrugCodeMapUpdater.ReplaceAsync(c, r, version, n => {
                    Check((string)Sql(other, "SELECT drugc FROM test_map") == "old");
                    return Task.CompletedTask;
                }));
            using (var r = t.CreateDataReader())
                Console.WriteLine(await DrugCodeMapUpdater.ReplaceAsync(c, r, version.AddDays(1), n => Task.CompletedTask));
            Check((bool)Sql(c, "SELECT is_generic IS NULL AND price=3.5 AND yj7='1234567' FROM drug_code_map WHERE drugc='0'"));
            Check(index.Equals(Sql(c, "SELECT 'idx_drug_code_map_yj'::regclass::oid")));
            t.Rows.Add("0", "1", "重複", 0, DBNull.Value);
            foreach (bool empty in new[] {false,true})
            {
                if (empty) t.Clear();
                try {
                    using (var r = t.CreateDataReader())
                        await DrugCodeMapUpdater.ReplaceAsync(c, r, version.AddDays(2), n => Task.CompletedTask);
                    throw new Exception("Expected rollback");
                }
                catch (PostgresException ex) when (!empty && ex.SqlState == "23505") { }
                catch (InvalidOperationException ex) when (empty && ex.Message.Contains("0件")) { }
                Check((long)Sql(c, "SELECT count(*) FROM test_map") == 30000);
                Check((DateTime)Sql(c, "SELECT source_version FROM drug_code_map_version WHERE id=1") == version.AddDays(1));
            }
            Console.WriteLine("Drug code map tests passed.");
        }
    }
}
