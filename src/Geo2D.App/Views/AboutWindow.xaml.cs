using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Geo2D.App.Services;

namespace Geo2D.App.Views;

/// <summary>About dialog: product name, version, tagline, author/contact, open-source credits.</summary>
public partial class AboutWindow : Window
{
    public const string ContactEmail = "edwardhehe@foxmail.com";

    /// <summary>Libraries actually referenced by this repo (NuGet / requirements / installer / third_party).</summary>
    private static readonly (string Name, string Url)[] OssLibraries =
    [
        ("HelixToolkit", "https://github.com/helix-toolkit/helix-toolkit"),
        ("CommunityToolkit.Mvvm", "https://github.com/CommunityToolkit/dotnet"),
        ("Microsoft.Data.Sqlite", "https://learn.microsoft.com/dotnet/standard/data/sqlite/"),
        ("SQLite", "https://www.sqlite.org/"),
        ("netDxf", "https://github.com/haplokuon/netDxf"),
        (".NET / WPF", "https://dotnet.microsoft.com/"),
        ("Gmsh", "https://gmsh.info/"),
        ("OpenSees", "https://opensees.berkeley.edu/"),
        ("OpenSees", "https://opensees.berkeley.edu/"),
        ("meshio", "https://github.com/nschloe/meshio"),
        ("Inno Setup", "https://jrsoftware.org/isinfo.php"),
    ];

    public AboutWindow(string version, string? gitShortHash = null)
    {
        InitializeComponent();
        ProductText.Text = Loc.Get("About.ProductName");
        VersionText.Text = Loc.Get("About.Version", version);
        TaglineText.Text = Loc.Get("About.Tagline");
        AuthorText.Text = Loc.Get("About.Author");
        EmailText.Text = Loc.Get("About.Email", ContactEmail);
        CopyrightText.Text = Loc.Get("About.Copyright");
        if (!string.IsNullOrEmpty(gitShortHash))
        {
            GitText.Text = Loc.Get("About.Git", gitShortHash);
            GitText.Visibility = Visibility.Visible;
        }

        BuildOssList();
    }

    private void BuildOssList()
    {
        OssTitle.Text = Loc.Get("About.Oss.Title");
        OssHint.Text = Loc.Get("About.Oss.Hint");
        OssPanel.Children.Clear();
        var copyTip = Loc.Get("About.Oss.CopyTip");
        var linkBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));

        foreach (var (name, url) in OssLibraries)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var nameBlock = new TextBlock
            {
                Text = name,
                Width = 168,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 8, 0),
            };
            DockPanel.SetDock(nameBlock, Dock.Left);

            var link = new Hyperlink(new Run(url))
            {
                NavigateUri = new Uri(url),
                ToolTip = copyTip,
            };
            link.RequestNavigate += OssLink_OnRequestNavigate;

            var urlBlock = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Foreground = linkBrush,
            };
            urlBlock.Inlines.Add(link);

            var copyItem = new MenuItem { Header = Loc.Get("About.Oss.Copy"), Tag = url };
            copyItem.Click += CopyUrl_OnClick;
            urlBlock.ContextMenu = new ContextMenu();
            urlBlock.ContextMenu.Items.Add(copyItem);

            // Ctrl+C / middle-click friendly: also copy on double-click of the URL text.
            urlBlock.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2)
                {
                    TryCopyUrl(url);
                    e.Handled = true;
                }
            };

            row.Children.Add(nameBlock);
            row.Children.Add(urlBlock);
            OssPanel.Children.Add(row);
        }
    }

    private static void OssLink_OnRequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // Ignore launch failures (offline / no default browser); URL remains copyable.
        }
        e.Handled = true;
    }

    private void CopyUrl_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string url })
            TryCopyUrl(url);
    }

    private static void TryCopyUrl(string url)
    {
        try { Clipboard.SetText(url); }
        catch { /* clipboard may be locked */ }
    }

    private void Ok_OnClick(object sender, RoutedEventArgs e) => Close();
}