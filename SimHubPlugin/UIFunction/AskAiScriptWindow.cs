using System;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DiyFfbPedal.UIFunction
{
    // Dialog that lets the user describe a pedal effect, builds a context-aware prompt,
    // copies it to the clipboard, and opens a free AI web UI (pre-filled when supported).
    public class AskAiScriptWindow : Window
    {
        private sealed class AiProvider
        {
            public string DisplayName { get; }
            public string BaseUrl { get; }
            public string QueryUrlTemplate { get; }

            public bool SupportsUrlPrefill
            {
                get { return !string.IsNullOrEmpty(QueryUrlTemplate); }
            }

            public AiProvider(string displayName, string baseUrl, string queryUrlTemplate)
            {
                DisplayName = displayName;
                BaseUrl = baseUrl;
                QueryUrlTemplate = queryUrlTemplate;
            }

            public override string ToString()
            {
                return DisplayName;
            }
        }

        private const int MaxUrlLength = 1950;
        private const string ExamplesUrl =
            "https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/blob/develop/docs/script_effects_examples.md";

        private static readonly AiProvider[] Providers = new AiProvider[]
        {
            new AiProvider("ChatGPT (Free, auto-fill)", "https://chatgpt.com/", "https://chatgpt.com/?q={0}"),
            new AiProvider("Claude (Free, auto-fill)", "https://claude.ai/new", "https://claude.ai/new?q={0}"),
            new AiProvider("Perplexity (Free, auto-fill)", "https://www.perplexity.ai/", "https://www.perplexity.ai/search?q={0}"),
            new AiProvider("Microsoft Copilot (Free, auto-fill)", "https://copilot.microsoft.com/", "https://copilot.microsoft.com/?q={0}"),
            new AiProvider("Google Gemini (Free, copy & paste)", "https://gemini.google.com/app", null),
        };

        private static AskAiScriptWindow _instance;

        private readonly PipelineScriptSlot _currentSlot;
        private readonly ComboBox _languageBox;
        private readonly ComboBox _outputBox;
        private readonly TextBox _promptBox;
        private readonly CheckBox _includeCurrentScript;
        private readonly ComboBox _providerBox;
        private readonly TextBlock _status;

        public static void ShowFor(Window owner, PipelineScriptSlot currentSlot = null)
        {
            if (_instance != null)
            {
                _instance.Close();
                _instance = null;
            }
            _instance = new AskAiScriptWindow(currentSlot);
            _instance.Closed += (s, e) => _instance = null;
            _instance.Show();
        }

        private AskAiScriptWindow(PipelineScriptSlot currentSlot)
        {
            _currentSlot = currentSlot;

            Title = Loc.T("TextScriptAskAiTitle", "Ask AI for Effect Script");
            Width = 540;
            Height = 440;
            MinWidth = 460;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0x25, 0x25, 0x25));
            Foreground = Brushes.White;

            var root = new DockPanel { Margin = new Thickness(12) };

            // Bottom buttons
            var buttonRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0),
            };
            DockPanel.SetDock(buttonRow, Dock.Bottom);

            var copyBtn = new Button
            {
                Content = Loc.T("TextScriptAskAiCopy", "Copy prompt"),
                Height = 26,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(0, 0, 8, 0),
            };
            copyBtn.Click += (s, e) => CopyPromptOnly();
            buttonRow.Children.Add(copyBtn);

            var openBtn = new Button
            {
                Content = Loc.T("TextScriptAskAiOpen", "Open AI"),
                Height = 26,
                Padding = new Thickness(14, 0, 14, 0),
                FontWeight = FontWeights.Bold,
            };
            openBtn.Click += (s, e) => OpenSelectedAi();
            buttonRow.Children.Add(openBtn);

            root.Children.Add(buttonRow);

            // Top: context row (Language, Output)
            var topStack = new StackPanel();
            DockPanel.SetDock(topStack, Dock.Top);

            var contextRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            contextRow.Children.Add(new TextBlock
            {
                Text = Loc.T("TextScriptLanguage", "Language:"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
            });
            _languageBox = new ComboBox { Width = 96, Height = 24, Margin = new Thickness(0, 0, 10, 0) };
            _languageBox.Items.Add(new ComboBoxItem { Content = "JavaScript", Tag = PipelineScriptLanguage.JavaScript });
            _languageBox.Items.Add(new ComboBoxItem { Content = "NCalc", Tag = PipelineScriptLanguage.NCalc });
            _languageBox.SelectedIndex = (currentSlot != null && currentSlot.Language == PipelineScriptLanguage.NCalc) ? 1 : 0;
            contextRow.Children.Add(_languageBox);

            contextRow.Children.Add(new TextBlock
            {
                Text = Loc.T("TextScriptOutput", "Output:"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
            });
            _outputBox = new ComboBox { Width = 150, Height = 24 };
            _outputBox.Items.Add(new ComboBoxItem { Content = Loc.T("TextScriptAskAiOutputAuto", "Auto (let AI choose)"), Tag = -1 });
            _outputBox.Items.Add(new ComboBoxItem { Content = Loc.T("TextScriptOutputAngle", "Pedal angle offset (deg)"), Tag = (int)EffectPipelineOffsetType.Angle_deg });
            _outputBox.Items.Add(new ComboBoxItem { Content = Loc.T("TextScriptOutputForce", "Force offset (N)"), Tag = (int)EffectPipelineOffsetType.Force_N });
            _outputBox.Items.Add(new ComboBoxItem { Content = Loc.T("TextScriptOutputRelative", "Relative force (0.1 = +10 %)"), Tag = (int)EffectPipelineOffsetType.ForceRelative });
            _outputBox.SelectedIndex = 0;
            contextRow.Children.Add(_outputBox);

            topStack.Children.Add(contextRow);

            topStack.Children.Add(new TextBlock
            {
                Text = Loc.T("TextScriptAskAiPromptLabel", "Describe the effect you want:"),
                Margin = new Thickness(0, 0, 0, 4),
            });
            root.Children.Add(topStack);

            // Middle-bottom info stack (hint, optional reference checkbox, AI provider, safety, status)
            var infoStack = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(infoStack, Dock.Bottom);

            infoStack.Children.Add(new TextBlock
            {
                Text = Loc.T("TextScriptAskAiExample", "Example: 25 Hz ABS vibration on brake pedal when ABS is active, stronger at high speed."),
                FontSize = 10,
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6),
            });

            bool hasCurrentScript = currentSlot != null && !string.IsNullOrWhiteSpace(currentSlot.Script);
            if (hasCurrentScript)
            {
                string slotName = string.IsNullOrWhiteSpace(currentSlot.Name) ? "current script" : currentSlot.Name.Trim();
                _includeCurrentScript = new CheckBox
                {
                    Content = string.Format(Loc.T("TextScriptAskAiIncludeCurrent", "Include current script (\"{0}\") as reference"), slotName),
                    Foreground = Brushes.LightGray,
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 0, 6),
                    IsChecked = false,
                };
                infoStack.Children.Add(_includeCurrentScript);
            }

            var providerRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var providerLabel = new TextBlock
            {
                Text = Loc.T("TextScriptAskAiService", "AI service (free):"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };
            DockPanel.SetDock(providerLabel, Dock.Left);
            providerRow.Children.Add(providerLabel);

            _providerBox = new ComboBox { Height = 24 };
            for (int i = 0; i < Providers.Length; i++)
            {
                _providerBox.Items.Add(Providers[i]);
            }
            _providerBox.SelectedIndex = 0;
            providerRow.Children.Add(_providerBox);
            infoStack.Children.Add(providerRow);

            infoStack.Children.Add(new TextBlock
            {
                Text = Loc.T("TextScriptAskAiSafety", "Note: Always review AI-generated scripts before enabling. Start with Gain 1 and small values."),
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xC1, 0x07)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4),
            });

            _status = new TextBlock
            {
                FontSize = 11,
                Foreground = Brushes.LightGreen,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 16,
            };
            infoStack.Children.Add(_status);
            root.Children.Add(infoStack);

            // Center: multiline desired effect description
            _promptBox = new TextBox
            {
                MinHeight = 110,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalAlignment = VerticalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Top,
                FontSize = 12,
                Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1B)),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                Padding = new Thickness(4),
            };
            root.Children.Add(_promptBox);

            Content = root;
            Loaded += (s, e) => _promptBox.Focus();
        }

        private PipelineScriptLanguage GetSelectedLanguage()
        {
            var item = _languageBox.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag is PipelineScriptLanguage)
            {
                return (PipelineScriptLanguage)item.Tag;
            }
            return PipelineScriptLanguage.JavaScript;
        }

        private string GetSelectedOutputRule()
        {
            var item = _outputBox.SelectedItem as ComboBoxItem;
            int tag = (item != null && item.Tag is int) ? (int)item.Tag : -1;
            if (tag == (int)EffectPipelineOffsetType.Angle_deg)
                return "Pedal angle offset (deg): + rotates pedal toward driver, safe limit +/-2 deg (start small, e.g. 0.05..0.2 deg).";
            if (tag == (int)EffectPipelineOffsetType.Force_N)
                return "Force offset (N): + makes pedal push back harder, safe limit +/-60 N (start small, e.g. 2..10 N).";
            if (tag == (int)EffectPipelineOffsetType.ForceRelative)
                return "Relative force: 0.1 = +10% heavier, safe limit +/-0.8.";
            return "Choose best output: Angle (deg, +/-2), Force (N, +/-60), or Relative force (+/-0.8).";
        }

        private string BuildPrompt(bool includeCurrent)
        {
            string userText = (_promptBox.Text ?? "").Trim();
            PipelineScriptLanguage lang = GetSelectedLanguage();

            var sb = new StringBuilder();
            sb.AppendLine("Write a SimHub DIY-Sim-Racing-FFB-Pedal effect script.");

            if (lang == PipelineScriptLanguage.JavaScript)
            {
                sb.AppendLine("Language: JavaScript (ES5 body of function(t, dt, prev, phase), must return a number; SimHub props via $prop('...'); persistent state via root.x; Math.sin/min/max).");
            }
            else
            {
                sb.AppendLine("Language: NCalc formula (variables: t, dt, prev, phase, pi; SimHub props via [Property.Name]; functions: Sin, Cos, Abs, Min, Max, Pow, Sqrt, Exp, Log, Round, Floor, Ceiling, Sign, if(cond,a,b); no isnull/timesincelastevent).");
            }

            sb.Append("Output: ").AppendLine(GetSelectedOutputRule());
            sb.AppendLine("Rules: 500 Hz sample rate (keep fast, no large loops); keep vibrations <= 40 Hz; use phase (with Frequency Hz field) when frequency varies; clamp output to safe small amplitudes and start with Gain = 1.");
            sb.AppendLine("Reply in the same language as my request. Provide: 1) Output type, 2) Gain, 3) Frequency field (if needed), 4) Script code.");
            sb.Append("Docs: ").AppendLine(ExamplesUrl);

            if (includeCurrent && _currentSlot != null && !string.IsNullOrWhiteSpace(_currentSlot.Script))
            {
                sb.AppendLine();
                sb.Append("Current script (").Append(_currentSlot.Language.ToString()).AppendLine("):");
                sb.AppendLine(_currentSlot.Script.Trim());
            }

            sb.AppendLine();
            sb.AppendLine("Desired effect:");
            sb.Append(userText);
            return sb.ToString();
        }

        private bool ValidateInput()
        {
            if (string.IsNullOrWhiteSpace(_promptBox.Text))
            {
                _status.Foreground = Brushes.Orange;
                _status.Text = Loc.T("TextScriptAskAiEmptyError", "Please describe the effect you want first.");
                _promptBox.Focus();
                return false;
            }
            return true;
        }

        private static bool TryCopyToClipboard(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void CopyPromptOnly()
        {
            if (!ValidateInput()) return;
            bool includeCurrent = _includeCurrentScript != null && _includeCurrentScript.IsChecked == true;
            string prompt = BuildPrompt(includeCurrent);
            if (TryCopyToClipboard(prompt))
            {
                _status.Foreground = Brushes.LightGreen;
                _status.Text = Loc.T("TextScriptAskAiCopied", "Prompt copied to clipboard.");
            }
            else
            {
                _status.Foreground = Brushes.Orange;
                _status.Text = Loc.T("TextScriptAskAiCopyFailed", "Could not access clipboard. Please try again.");
            }
        }

        private void OpenSelectedAi()
        {
            if (!ValidateInput()) return;

            var provider = _providerBox.SelectedItem as AiProvider;
            if (provider == null) provider = Providers[0];

            bool includeCurrent = _includeCurrentScript != null && _includeCurrentScript.IsChecked == true;
            string fullPrompt = BuildPrompt(includeCurrent);
            bool copied = TryCopyToClipboard(fullPrompt);

            string targetUrl = provider.BaseUrl;
            bool prefilled = false;
            bool tooLongForUrl = false;

            if (provider.SupportsUrlPrefill)
            {
                string candidate = string.Format(provider.QueryUrlTemplate, Uri.EscapeDataString(fullPrompt));
                if (candidate.Length <= MaxUrlLength)
                {
                    targetUrl = candidate;
                    prefilled = true;
                }
                else
                {
                    tooLongForUrl = true;
                }
            }

            try
            {
                Process.Start(new ProcessStartInfo(targetUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _status.Foreground = Brushes.OrangeRed;
                _status.Text = ex.Message;
                return;
            }

            _status.Foreground = Brushes.LightGreen;
            if (prefilled)
            {
                _status.Text = copied
                    ? string.Format(Loc.T("TextScriptAskAiOpenedPrefilled", "Opened {0} with prompt (also copied to clipboard)."), provider.DisplayName)
                    : string.Format(Loc.T("TextScriptAskAiOpenedPrefilledNoClip", "Opened {0} with prompt."), provider.DisplayName);
            }
            else if (tooLongForUrl)
            {
                _status.Text = copied
                    ? Loc.T("TextScriptAskAiOpenedTooLong", "Prompt was too long for URL; full prompt copied to clipboard — press Ctrl+V in the AI page.")
                    : Loc.T("TextScriptAskAiOpenedManualNoClip", "Prompt was too long for URL and clipboard failed; use Copy prompt.");
            }
            else
            {
                _status.Text = copied
                    ? string.Format(Loc.T("TextScriptAskAiOpenedPaste", "Prompt copied to clipboard. Paste (Ctrl+V) into {0}."), provider.DisplayName)
                    : string.Format(Loc.T("TextScriptAskAiOpenedManualNoClip2", "Opened {0}. Copy prompt manually if needed."), provider.DisplayName);
            }
        }
    }
}
