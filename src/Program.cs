using System;
using System.Threading;
using System.Windows;

namespace WinCenter
{
    public static class Program
    {
        private static Mutex _appMutex;

        [STAThread]
        public static void Main()
        {
            bool createdNew;
            _appMutex = new Mutex(true, "Local\\WinCenterNativeExe", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("O WinCenter já está rodando (verifique a bandeja do sistema ou barra de tarefas).",
                    "WinCenter", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var app = new Application();
                var controller = new MainController();
                app.Run(controller.Window);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao iniciar o WinCenter:\n\n" + ex.Message,
                    "WinCenter", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                try { _appMutex.ReleaseMutex(); } catch { }
            }
        }
    }
}
