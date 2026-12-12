using System;
using System.ComponentModel;

namespace DiyFfbPedal.UIStyles
{
    /// <summary>
    /// Page and tile widths that follow the width SimHub gives the plugin, like SimHub's own pages:
    /// controls keep their size, the main column grows. SimHub caps every page at
    /// SHLimitedWidthSectionConfiguration.DefaultWidthLimit (1400 px).
    /// One shared instance, because every UIFunction control merges its own copy of DefaultStyles.xaml
    /// and a resource could not be changed for all of them.
    /// XAML: Width="{Binding TileWidth, Source={x:Static lay:LayoutMetrics.Current}}"
    /// Fixed widths (sidebar, gaps) stay in DefaultStyles.xaml.
    /// </summary>
    public sealed class LayoutMetrics : INotifyPropertyChanged
    {
        public static LayoutMetrics Current { get; } = new LayoutMetrics();

        // Widths of the original fixed layout; everything grows by the same extra width.
        public const double DesignContentWidth = 924; // the main TabControl
        private const double DesignPageWidth = 917;
        private const double DesignTileWidth = 687;  // page - sidebar 202 - gap 8 - 20 for the step pages scroll bar
        private const double DesignStepWidth = 707;   // PEDALS step pages (tile column + its scroll bar)
        private const double DesignScriptWidth = 679; // script panel inside the effects tile

        public const double MaxContentWidth = 1400;   // SimHub's page width limit

        private double _extra;

        public double ContentWidth => DesignContentWidth + _extra;
        public double PageWidth => DesignPageWidth + _extra;
        public double TileWidth => DesignTileWidth + _extra;
        public double StepWidth => DesignStepWidth + _extra;
        public double ScriptWidth => DesignScriptWidth + _extra;

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Sets the width available for the content (without the vertical scroll bar).</summary>
        public void SetAvailableWidth(double availableWidth)
        {
            if (double.IsNaN(availableWidth) || availableWidth <= 0) return;

            double extra = Math.Floor(Math.Min(availableWidth, MaxContentWidth) - DesignContentWidth);
            if (extra < 0) extra = 0;
            if (extra == _extra) return;

            _extra = extra;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)); // all properties changed
        }
    }

    /// <summary>
    /// Adds ConverterParameter (may be negative) to a layout width, for content that fills a tile minus fixed parts:
    /// Width="{Binding TileWidth, Source={x:Static lay:LayoutMetrics.Current}, Converter={StaticResource LayoutOffset}, ConverterParameter=-110}"
    /// </summary>
    public sealed class LayoutOffsetConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            double width = value is double d ? d : 0;
            double offset = 0;
            if (parameter != null) double.TryParse(parameter.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out offset);
            return Math.Max(0, width + offset);
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
