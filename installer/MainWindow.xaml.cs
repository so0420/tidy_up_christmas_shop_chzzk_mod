using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ChzzkChaosInstaller
{
    public partial class MainWindow : Window
    {
        private readonly MainVM vm;

        public MainWindow()
        {
            InitializeComponent();
            // 작은 화면(예: 1920x1080 에 150% 배율)에서도 창이 화면 안에 들어오게 한다.
            var work = SystemParameters.WorkArea;
            if (Height > work.Height - 16) Height = work.Height - 16;
            if (Width > work.Width - 16) Width = work.Width - 16;
            DataContext = vm = new MainVM();
            Closing += (s, e) => vm.OnClosing();
            LogBox.TextChanged += (s, e) => LogBox.ScrollToEnd();
            // 숫자 칸은 칸을 벗어날 때 반영된다. Enter 로도 바로 반영되게 한다.
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && e.OriginalSource is TextBox tb && !tb.AcceptsReturn)
                {
                    tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                    tb.SelectAll();
                    e.Handled = true;
                }
            };
        }
    }
}
