using Npgsql;

namespace OQSDrug
{
    internal sealed partial class AuthenticationService
    {
        // ログイン時に確定した接続先とCAを固定。通常処理とは物理接続を共有しない。
        internal NpgsqlConnection CreateAnalyticsConnection()
        {
            var settings = new NpgsqlConnectionStringBuilder(connectionString)
            {
                ApplicationName = "OQSDrug Analytics", Pooling = false, Enlist = false,
                Timeout = 5, CommandTimeout = 35, IncludeErrorDetail = false
            };
            return CommonFunctions.CreatePgConnection(settings.ConnectionString, sessionCA);
        }
    }
}
