using System;
using System.IO;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Npgsql;
using OQSDrug;
using OQSDrug.Analytics;

// No user settings, production server, or log files are used.
namespace OQSDrug.Properties
{
    internal class Settings
    {
        internal static Settings Default = new Settings();
        internal string PGTlsCA => "";
    }
}
namespace OQSDrug
{
    internal static class CommonFunctions
    {
        public static NpgsqlConnection CreatePgConnection(string cs, string ca) => new NpgsqlConnection(cs);
        public static Task AddLogAsync(string message, bool fileOnly = false) => Task.CompletedTask;
    }
}

internal static class AnalyticsTests
{
    const string View = "analytics.v_drug_analytics";
    const string Count = "SELECT count(*) FROM " + View;
    static void Check(bool success, string label)
    {
        if (!success) throw new Exception(label);
    }
    static object Sql(NpgsqlConnection c,string sql)
    {
        using (var cmd = new NpgsqlCommand(sql,c)) return cmd.ExecuteScalar();
    }
    static Task<AnalyticsResult> Run(string input, int rows=100, int seconds=5, CancellationToken token=default)
        => AnalyticsQueryService.RunAsync(input,rows,seconds,token);

    static async Task Deny(string label)
    {
        try { await Run(Count); }
        catch (AnalyticsException ex) { Console.WriteLine("PASS: "+label+" "+ex.Message); return; }
        throw new Exception("Should reject "+label);
    }

    // Exercise the actual message loop, including the asynchronous permission check and default query.
    static void TestForm()
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            using (var form = new AnalyticsForm { Opacity=0, ShowInTaskbar=false })
            using (var timer = new System.Windows.Forms.Timer { Interval=50 })
            {
                var grid = Find<DataGridView>(form, c => true);
                var run = Find<Button>(form, c => c.Text.Contains("F5"));
                int ticks=0;
                bool started=false;
                timer.Tick += (s,e) =>
                {
                    if (++ticks > 200)
                    {
                        failure = new TimeoutException("UI did not finish");
                        timer.Stop(); form.Close();
                    }
                    else if (!started && run.Enabled)
                    {
                        started=true;
                        run.PerformClick();
                    }
                    else if (started && grid.Rows.Count==1 && grid.Columns.Count==3)
                    {
                        timer.Stop(); form.Close();
                    }
                };
                timer.Start();
                Application.Run(form);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw failure;
        Console.WriteLine("PASS: WinForms permission check and sample query");
    }

    static T Find<T>(Control parent, Func<T,bool> predicate) where T : Control
    {
        foreach (Control c in parent.Controls)
        {
            if (c is T match && predicate(match)) return match;
            var child = Find(c,predicate);
            if (child != null) return child;
        }
        return null;
    }

    [STAThread]
    static void Main(string[] args)
    {
        using (var form = new AnalyticsForm()) Check(form.Controls.Count>0,"form");
        foreach (var sql in new[] {
            "delete from "+View, Count+"; SELECT 1", Count+" --comment", Count+" /*x*/",
            "WITH x AS (DELETE FROM "+View+" RETURNING *) SELECT * FROM x",
            "select * from public.drug_history", "SELECT * FROM pg_catalog.pg_authid",
            "SELECT * FROM (SELECT * FROM public.oqs_app_users) AS x", "select * into x from "+View,
            Count+" FOR UPDATE", "SET ROLE postgres", "COPY "+View+" TO STDOUT",
            "SELECT pg_sleep(2) FROM "+View, "select pg_catalog.count(*) from "+View,
            "SELECT set_config('role','postgres',true) FROM "+View, Count+" UNION SELECT * FROM x",
            "SELECT $$a$$ FROM "+View, Count+" WHERE 1=1;DELETE FROM x", Count+" JOIN x ON true"
        }) {
            try { SqlValidationService.Compile(sql); throw new Exception("Invalid SQL accepted: "+sql); }
            catch (FormatException) { }
        }
        Console.WriteLine("PASS: form construction and restricted grammar");
        Task.Run(() => Integration(args,Console.ReadLine())).GetAwaiter().GetResult();
    }

    static async Task TestSetup(NpgsqlConnection db)
    {
        Func<string,bool> unexpected = message => throw new Exception("Unexpected confirmation");
        var token = CancellationToken.None;
        const string empty = "SELECT to_regnamespace('analytics') IS NULL AND to_regrole('oqs_analytics') IS NULL";
        Check(!await AnalyticsSetupService.EnsureAsync(m => false,token), "declined");
        Check((bool)Sql(db,empty),"decline changed schema");
        AppAuthentication.Current.Administrator = false;
        try { await AnalyticsSetupService.EnsureAsync(unexpected,token); throw new Exception("non-admin setup"); }
        catch (InvalidOperationException) {}
        AppAuthentication.Current.Administrator = true;
        Sql(db,"CREATE SCHEMA analytics");
        try { await AnalyticsSetupService.EnsureAsync(unexpected,token); throw new Exception("schema collision"); }
        catch (AnalyticsException ex) when (ex.Message.Contains("競合")) {}
        Sql(db,"DROP SCHEMA analytics; ALTER TABLE drug_code_map RENAME TO unavailable");
        try { await AnalyticsSetupService.EnsureAsync(m => true,token); throw new Exception("missing map"); }
        catch (AnalyticsException ex) when (ex.Message.Contains("マスタ")) {}
        Check((bool)Sql(db,empty),"DDL not rolled back");
        Sql(db,"ALTER TABLE unavailable RENAME TO drug_code_map");
        await Task.WhenAll(AnalyticsSetupService.EnsureAsync(m => true,token),
                           AnalyticsSetupService.EnsureAsync(m => true,token));
        const string salt = "SELECT salt FROM analytics.patient_salt";
        var before = Sql(db,salt);
        Check(await AnalyticsSetupService.EnsureAsync(unexpected,token),"repeat");
        Check((bool)Sql(db,"SELECT has_database_privilege('oqs_analytics',current_database(),'TEMP')"),"PUBLIC changed");
        Sql(db,"COMMENT ON SCHEMA analytics IS 'OQSDrug Analytics v999'");
        try { await AnalyticsSetupService.EnsureAsync(unexpected,token); throw new Exception("downgrade"); }
        catch (AnalyticsException ex) when (ex.Message.Contains("競合")) {}
        Sql(db,"COMMENT ON SCHEMA analytics IS 'OQSDrug Analytics v0'");
        Check(await AnalyticsSetupService.EnsureAsync(unexpected,token),"version upgrade");
        Sql(db,"REVOKE SELECT ON analytics.v_drug_analytics FROM oqs_analytics");
        Check(await AnalyticsSetupService.EnsureAsync(unexpected,token),"grant repair");
        Sql(db,"DROP VIEW analytics.v_drug_analytics");
        Check(await AnalyticsSetupService.EnsureAsync(unexpected,token),"view repair");
        Check(before.Equals(Sql(db,salt)),"changed patient salt");
        Check((long)Sql(db,"SELECT count(*) FROM oqs_app_audit WHERE action='analytics.setup.install.ok'")==1,"setup race");
        Console.WriteLine("PASS: setup consent, role, conflict, rollback, concurrency, upgrade, repair and salt");
    }

    static async Task Integration(string[] args,string password)
    {
        var cs = $"Host=127.0.0.1;Port={int.Parse(args[0])};Database=postgres;Username=oqs_analytics_test;Password={password};Pooling=false";
        using (var db = new NpgsqlConnection(cs))
        {
            db.Open();
            Sql(db, @"CREATE TABLE drug_history(ptidmain int,ptname text,metrmonth text,metrdihcd text,metrdihnm text,
                      prlshcd text,prlshnm text,prisorg int,source int,drugc text,drugn text,ingren text,qua1 float8,times int,unit text,revised boolean);
                      CREATE TABLE drug_code_map(drugc text primary key,yj_code text,is_generic boolean);
                      CREATE TABLE oqs_app_users(user_id text,enabled bool,stamp text,administrator bool,must_change_password bool);
                      CREATE TABLE oqs_app_audit(user_id text,terminal text,windows_user text,action text,target varchar(128),outcome text,auth_method text);
                      INSERT INTO oqs_app_users VALUES ('admin',true,'sample',true,false);
                      INSERT INTO drug_code_map VALUES ('a','123456789012',true);
                      INSERT INTO drug_history VALUES
                      (1,'private','202603','0040000000','薬局','0010000000','院外',2,1,'a','テスト','成分',1.5,7,'g',false),
                      (1,'private','202604','0010000001','自院','','',1,1,'a','自院薬','成分',2,3,'錠',NULL),
                      (2,'private','202613','','','','',2,2,'b','=1+1',NULL,NULL,NULL,NULL,false),
                      (2,'private','bad',NULL,NULL,NULL,NULL,2,1,NULL,NULL,NULL,NULL,NULL,NULL,true);
                      CREATE ROLE postgres LOGIN SUPERUSER PASSWORD '"+password+@"';
                      CREATE ROLE oqs_app LOGIN PASSWORD '"+password+@"';
                      GRANT SELECT ON oqs_app_users TO oqs_app;
                      GRANT INSERT ON oqs_app_audit TO oqs_app;");
            var app = cs.Replace("Username=oqs_analytics_test","Username=oqs_app");
            AppAuthentication.Current = new AppUser { Id="admin", Administrator=true, Stamp="sample" };
            AppAuthentication.Service = new AuthenticationService(app);
            await Deny("no role");
            Sql(db,File.ReadAllText(Path.Combine(Path.GetDirectoryName(args[1]),"00_check_environment.sql")));
            var postgres = cs.Replace("Username=oqs_analytics_test","Username=postgres");
            AppAuthentication.Service = new AuthenticationService(postgres);
            await TestSetup(db);
            AppAuthentication.Service = new AuthenticationService(app);
            Sql(db,"GRANT oqs_analytics TO oqs_app WITH INHERIT FALSE, SET TRUE");
            await Deny("PUBLIC TEMP");
            Sql(db,"REVOKE TEMP ON DATABASE postgres FROM PUBLIC");
            AppAuthentication.Service = new AuthenticationService(cs);
            await Deny("other superuser");
            AppAuthentication.Service = new AuthenticationService(postgres);
            await Run("");
            Check((long)(await Run(Count)).Table.Rows[0][0]==3,"postgres without explicit membership");
            TestForm();
            Sql(db,"ALTER ROLE oqs_analytics CREATEDB");
            await Deny("postgres with privileged analysis role");
            Sql(db,"ALTER ROLE oqs_analytics NOCREATEDB; GRANT SELECT ON oqs_app_users TO oqs_analytics");
            await Deny("postgres with access to authentication data");
            Sql(db,"REVOKE SELECT ON oqs_app_users FROM oqs_analytics");
            Console.WriteLine("PASS: postgres compatibility and role restrictions");
            AppAuthentication.Service = new AuthenticationService(app);
            await Run("");
            TestForm();
            Sql(db,"GRANT SELECT(ptname) ON drug_history TO PUBLIC");
            await Deny("PUBLIC patient column");
            Sql(db,"REVOKE SELECT(ptname) ON drug_history FROM PUBLIC");
            foreach (var login in new[]{app,postgres})
            using (var limited = new NpgsqlConnection(login))
            {
                limited.Open();
                Sql(limited,"SET ROLE oqs_analytics");
                foreach (var table in new[]{"drug_history","oqs_app_users","analytics.patient_salt"})
                {
                    try { Sql(limited,"SELECT * FROM "+table); throw new Exception("DB allowed "+table); }
                    catch (PostgresException e) when (e.SqlState=="42501") {}
                }
            }
            Check((long)(await Run(Count)).Table.Rows[0][0]==3,"revised");
            var a = await Run("WITH d AS (SELECT * FROM "+View+" WHERE prisorg <> 1) "+
                "SELECT institution_name, unit, sum(total_quantity) AS qty, fiscal_year, count(distinct patient_key) AS patients, "+
                "row_number() OVER (ORDER BY fiscal_year) AS n FROM d GROUP BY institution_name, unit, fiscal_year ORDER BY n;");
            Check(a.Table.Rows.Count==2 && (string)a.Table.Rows[0][0]=="院外" && (decimal)a.Table.Rows[0][2]==10.5m &&
                (int)a.Table.Rows[0][3]==2025 && (long)a.Table.Rows[0][4]==1 && a.Table.Rows[1].IsNull(3),"aggregation");
            var b = await Run("SELECT drug_name, record_month, yj7 FROM "+View+" WHERE drug_name = '=1+1'");
            Check(b.Table.Rows.Count==1 && b.Table.Rows[0].IsNull(1) && b.Table.Rows[0].IsNull(2),"unmapped");
            var path=Path.Combine(args[2],"test.csv");
            CsvExportService.Write(path,b.Table.DefaultView);
            Check(File.ReadAllText(path).Contains("\"'=1+1\"") && File.ReadAllBytes(path)[0]==239,"CSV");
            Check((await Run("SELECT * FROM "+View,1)).Limit!=null,"row limit");
            Sql(db,@"INSERT INTO drug_history(drugc,drugn)
                     SELECT 'size',repeat('薬',250) FROM generate_series(1,8000)");
            var large = await Run("SELECT drug_name,drug_name,drug_name FROM "+View+" WHERE drug_code='size'",10000);
            Check(large.Limit=="16 MB上限" && large.Table.Rows.Count<8000,"byte limit");
            Check((long)Sql(db,"SELECT count(*) FROM oqs_app_audit WHERE target LIKE '%=1+1%'")==0,"audit");
            Console.WriteLine("PASS: role, view, CTE, window, grouping, quantities, NULL, CSV, row limit and audit");
            Sql(db,"BEGIN; LOCK TABLE public.drug_history IN ACCESS EXCLUSIVE MODE");
            using (var cts = new CancellationTokenSource(350))
            {
                try { await Run(Count,100,5,cts.Token); throw new Exception("ignored cancellation"); }
                catch (OperationCanceledException) when (cts.IsCancellationRequested) {}
            }
            try { await Run(Count,100,1); throw new Exception("ignored timeout"); }
            catch (AnalyticsException e) when (e.Message.Contains("制限時間")) {}
            Sql(db,"ROLLBACK");
            await Run(Count);
            AppAuthentication.Current.Administrator=false;
            try { await Run(Count); throw new Exception("non-admin accepted"); }
            catch (InvalidOperationException) {}
            Console.WriteLine("PASS: cancellation, timeout, recovery and administrator check");
        }
    }
}
