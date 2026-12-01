using Avalonia.Controls;

namespace AGS_TranslationEditor.Views
{
    public partial class AboutDialog : Window
    {
        public AboutDialog()
        {
            InitializeComponent();
            this.FindControl<Button>("BtnOK")!.Click += (s, e) => Close();
            this.FindControl<TextBlock>("TxtVersion")!.Text = AGSTools.UpdateCheck.CurrentVersion is { } v
                ? AGSFontEditor.Localization.Loc.F("Version {0}", v.ToString(3))
                : AGSFontEditor.Localization.Loc.T("Development build");
        }
    }
}
