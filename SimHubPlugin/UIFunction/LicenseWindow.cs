using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DiyFfbPedal.UIFunction
{
    /// <summary>
    /// License / third-party notice popup, opened from the "License" link in the help footer.
    /// </summary>
    public class LicenseWindow : Window
    {
        private readonly UIStyles.LayoutMetrics _layoutMetrics = new UIStyles.LayoutMetrics();
        private const double TileToStep = 20;   // StepWidth - TileWidth (707 - 687)

        public LicenseWindow()
        {
            Title = "License";
            Width = 760;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
            Foreground = Brushes.White;

            Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new System.Uri("/DiyFfbPedal;component/UIStyles/DefaultStyles.xaml", System.UriKind.Relative)
            });
            UIStyles.LayoutMetrics.SetMetrics(this, _layoutMetrics);

            var body = new Grid { Margin = new Thickness(10) };
            body.Children.Add(new SystemSetting_License { HorizontalAlignment = HorizontalAlignment.Left });
            // license tile fills the window width
            body.SizeChanged += (s, e) => _layoutMetrics.SetStepColumnWidth(body.ActualWidth + TileToStep, 500, 1400);
            Content = body;
        }
    }
}
