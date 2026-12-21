using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ChzzkChaosInstaller
{
    /// <summary>개발용: 화면 밖에 창을 띄워 페이지마다 PNG 로 저장한다 (-snapshot 폴더 [게임폴더]).</summary>
    internal static class Snapshot
    {
        public static int Run(Application app, string outDir, string game)
        {
            Directory.CreateDirectory(outDir);
            var w = new MainWindow { Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
            var vm = (MainVM)w.DataContext;
            app.Startup += (s, e) =>
            {
                w.Show();
                if (game != null) vm.GameDir = game;
                var steps = new (string page, Action prep)[]
                {
                    ("install", null), ("chzzk", null), ("rules", () => vm.SelectedRule = vm.Rules.FirstOrDefault(r => r.Entries.Any(x => x.IsBundle)) ?? vm.SelectedRule),
                    ("rules2", () => { vm.SelectedRule = vm.Rules[1]; vm.SelectedRule.Entries[0].Expanded = true; }),
                    ("effects", null), ("options", null), ("share", null), ("json", null),
                };
                int i = 0;
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                t.Tick += (s2, e2) =>
                {
                    if (i > 0) Save(w, Path.Combine(outDir, (i - 1) + "_" + steps[i - 1].page + ".png"));
                    if (i >= steps.Length) { t.Stop(); w.Close(); return; }
                    vm.Page = steps[i].page.TrimEnd('2');
                    steps[i].prep?.Invoke();
                    i++;
                };
                t.Start();
            };
            return app.Run(w);
        }

        private static void Save(Window w, string path)
        {
            var root = (FrameworkElement)w.Content;
            root.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(root);
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle((Brush)Application.Current.Resources["Bg"], null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            }
            bmp.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(path)) enc.Save(f);
        }
    }
}
