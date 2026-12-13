using System;
using System.ComponentModel;

namespace DiyFfbPedal.UIStyles
{
    /// <summary>
    /// Page and tile widths that follow the width SimHub gives the plugin, like SimHub's own pages:
    /// controls keep their size, the main column grows. SimHub caps every page at
    /// SHLimitedWidthSectionConfiguration.DefaultWidthLimit (1400 px).
    /// An object instead of resources, because every UIFunction control merges its own copy of DefaultStyles.xaml
    /// and a resource could not be changed for all of them.
    /// The instance is an inherited attached property: the plugin page uses <see cref="Current"/>, a window that
    /// hosts the same controls with another width (ConfigEditorWindow) sets its own instance on itself.
    /// XAML: Width="{lay:Layout TileWidth}" (see LayoutExtension)
    /// Fixed widths (sidebar, gaps) stay in DefaultStyles.xaml.
    /// </summary>
    public sealed class LayoutMetrics : INotifyPropertyChanged
    {
        public static LayoutMetrics Current { get; } = new LayoutMetrics();

        public static readonly System.Windows.DependencyProperty MetricsProperty =
            System.Windows.DependencyProperty.RegisterAttached("Metrics", typeof(LayoutMetrics), typeof(LayoutMetrics),
                new System.Windows.FrameworkPropertyMetadata(Current, System.Windows.FrameworkPropertyMetadataOptions.Inherits));

        public static LayoutMetrics GetMetrics(System.Windows.DependencyObject element) => (LayoutMetrics)element.GetValue(MetricsProperty);
        public static void SetMetrics(System.Windows.DependencyObject element, LayoutMetrics value) => element.SetValue(MetricsProperty, value);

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
            SetExtra(Math.Max(0, extra));
        }

        /// <summary>
        /// For a window that hosts the step pages (ConfigEditorWindow): sets the width of its step column.
        /// May shrink below the design width down to <paramref name="minStepWidth"/>.
        /// </summary>
        public void SetStepColumnWidth(double stepColumnWidth, double minStepWidth, double maxStepWidth)
        {
            if (double.IsNaN(stepColumnWidth) || stepColumnWidth <= 0) return;
            double width = Math.Max(minStepWidth, Math.Min(maxStepWidth, stepColumnWidth));
            SetExtra(Math.Floor(width - DesignStepWidth));
        }

        private void SetExtra(double extra)
        {
            if (extra == _extra) return;
            _extra = extra;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)); // all properties changed
        }
    }

    /// <summary>
    /// XAML shorthand for a layout width of the window the element is in:
    /// Width="{lay:Layout TileWidth}" or, for content that fills a tile minus fixed parts, Width="{lay:Layout TileWidth, Offset=-110}".
    /// Builds the binding with the DependencyProperty object; a text path "(lay:LayoutMetrics.Metrics).TileWidth"
    /// does not resolve on every element (PathError on the plugin's own UserControls).
    /// </summary>
    [System.Windows.Markup.MarkupExtensionReturnType(typeof(object))]
    public sealed class LayoutExtension : System.Windows.Markup.MarkupExtension
    {
        public LayoutExtension() { }
        public LayoutExtension(string property) { Property = property; }

        [System.Windows.Markup.ConstructorArgument("property")]
        public string Property { get; set; }

        public double Offset { get; set; }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var binding = new System.Windows.Data.Binding
            {
                Path = new System.Windows.PropertyPath("(0)." + Property, LayoutMetrics.MetricsProperty),
                RelativeSource = System.Windows.Data.RelativeSource.Self,
                Mode = System.Windows.Data.BindingMode.OneWay,
            };
            if (Offset != 0)
            {
                binding.Converter = new LayoutOffsetConverter();
                binding.ConverterParameter = Offset.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            return binding.ProvideValue(serviceProvider);
        }
    }

    /// <summary>
    /// Adds ConverterParameter (may be negative) to a layout width, for content that fills a tile minus fixed parts:
    /// used by {lay:Layout TileWidth, Offset=-110}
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
