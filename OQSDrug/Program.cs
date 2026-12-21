using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace OQSDrug
{
    internal static class Program
    {
        private static Mutex app_mutex;

        [STAThread]
        static void Main()
        {
            // ミューテックス作成
            app_mutex = new Mutex(false, "Global\\OQSDRUG_001");

            // ミューテックスの所有権を要求する
            if (!app_mutex.WaitOne(0, false))
            {
                MessageBox.Show("このアプリケーションは複数起動できません。");
                return;
            }

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // Upgrade the connection settings before authentication.
                if (!Properties.Settings.Default.IsUpgrade)
                {
                    Properties.Settings.Default.Upgrade();
                    Properties.Settings.Default.IsUpgrade = true;
                    Properties.Settings.Default.Save();
                }
                if (Properties.Settings.Default.DBtype == "pg")
                {
                    bool required = true;
                    try
                    {
                        var service = AppAuthentication.ConfiguredService();
                        service.Initialize();
                        required = service.RequiresLogin();
                    }
                    catch (Exception) { /* Keep login and connection recovery available. */ }
                    if (required)
                        using (var login = new AuthenticationLoginForm())
                            if (login.ShowDialog() != DialogResult.OK) return;
                }
                Application.Run(new Form1());
            }
            finally
            {
                // ミューテックスを解放
                app_mutex.ReleaseMutex();
            }
        }
    }
}
