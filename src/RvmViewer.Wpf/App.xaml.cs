using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace RvmViewer.Wpf
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += OnUnhandledException;

            var window = new MainWindow();
            MainWindow = window;
            window.Show();

            // "연결 프로그램" 또는 명령줄로 전달된 RVM 파일 열기
            if (e.Args.Length > 0 && File.Exists(e.Args[0]))
            {
                var _ = window.ViewModel.LoadAsync(e.Args[0]);
            }
        }

        private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            var window = MainWindow as MainWindow;
            window?.ViewModel.Log("[처리되지 않은 예외] " + e.Exception);
            MessageBox.Show(e.Exception.Message, "오류", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
