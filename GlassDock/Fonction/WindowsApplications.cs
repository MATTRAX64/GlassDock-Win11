using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace GlassDock;

public partial class MainWindow
{
    private const string WindowsAppsFolder = @"shell:AppsFolder\";

    internal static IReadOnlyList<DockItem> WindowsApplications()
    {
        var result = new Dictionary<string, DockItem>(StringComparer.OrdinalIgnoreCase);
        object? shell = null, folder = null, entries = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
            folder = ((dynamic)shell!).NameSpace("shell:AppsFolder");
            if (folder is null) return [];
            entries = ((dynamic)folder).Items();
            var count = (int)((dynamic)entries!).Count;
            for (int i = 0; i < count; i++)
            {
                object? entry = null;
                try
                {
                    entry = ((dynamic)entries!).Item(i);
                    if (entry is null || (bool)((dynamic)entry).IsFolder) continue;
                    var name = (string?)((dynamic)entry).Name;
                    var address = (string?)((dynamic)entry).Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(address)) continue;
                    // Keep the shell's registered identifier so packaged updates and shortcut arguments are handled by Windows.
                    var path = WindowsAppsFolder + address;
                    result.TryAdd(path, new DockItem { Name = name, Path = path });
                }
                catch (COMException) { }
                finally { ReleaseShellObject(entry); }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            Trace.TraceWarning("GlassDock AppsFolder: {0}", ex.Message);
        }
        finally
        {
            ReleaseShellObject(entries);
            ReleaseShellObject(folder);
            ReleaseShellObject(shell);
        }
        return result.Values.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static void ReleaseShellObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    private void OpenWindowsApplications(object sender, RoutedEventArgs e)
    {
        var applications = WindowsApplications();
        var body = new StackPanel();
        var search = new TextBox { Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(search, "Rechercher une application");
        body.Children.Add(search);
        var list = new ListBox { DisplayMemberPath = nameof(DockItem.Name), Height = 276, Margin = new Thickness(0, 0, 0, 8) };
        body.Children.Add(list);
        var pin = new Button { Content = "Épingler au dock", IsEnabled = false, Margin = new Thickness(0, 0, 0, 6) };
        body.Children.Add(pin);
        var browse = new Button { Content = "Choisir un fichier ou un raccourci…" };
        body.Children.Add(browse);
        var status = new TextBlock { Foreground = Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(status);

        bool Pinned(DockItem candidate) => AllItems(items).Any(item => item.Children is null &&
            string.Equals(item.Path, candidate.Path, StringComparison.OrdinalIgnoreCase));

        void Filter()
        {
            var query = search.Text.Trim();
            var found = applications.Where(app => app.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            list.ItemsSource = found;
            if (found.Length != 0) list.SelectedIndex = 0;
            status.Text = found.Length == 0 ? "Aucune application trouvée." : "";
        }

        void PinSelected()
        {
            if (list.SelectedItem is not DockItem candidate || Pinned(candidate)) return;
            items.Add(candidate);
            Save();
            pin.IsEnabled = false;
            status.Text = candidate.Name + " est épinglée.";
        }

        search.TextChanged += (_, _) => Filter();
        list.SelectionChanged += (_, _) =>
        {
            pin.IsEnabled = list.SelectedItem is DockItem candidate && !Pinned(candidate);
            pin.Content = list.SelectedItem is DockItem selected && Pinned(selected) ? "Déjà épinglée" : "Épingler au dock";
        };
        pin.Click += (_, _) => PinSelected();
        list.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(list, source) is ListBoxItem)
                PinSelected();
        };
        body.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            PinSelected();
            e.Handled = true;
        };
        browse.Click += (_, _) => { utilityPanel?.Close(); PickApp(items); };
        Filter();
        ShowPanel("Épingler une application Windows", 432, body);
        search.Focus();
    }

    private static BitmapSource? WindowsApplicationIcon(string path)
    {
        // La vraie icône de l'application moderne (Paramètres, Store...), en 64 px.
        if (ShellIcons.For(path) is { } sharp) return sharp;
        if (Native.SHParseDisplayName(path, IntPtr.Zero, out var item, 0, out _) != 0 || item == IntPtr.Zero)
            return null;
        try
        {
            var info = new Native.SHFILEINFO();
            if (Native.SHGetFileInfo(item, 0, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(), 0x108) == IntPtr.Zero
                || info.hIcon == IntPtr.Zero) return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
                image.Freeze();
                return image;
            }
            finally { Native.DestroyIcon(info.hIcon); }
        }
        finally { Marshal.FreeCoTaskMem(item); }
    }
}

internal static partial class Native
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    internal static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint attributes, out uint result);

    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW", CharSet = CharSet.Unicode)]
    internal static extern IntPtr SHGetFileInfo(IntPtr item, uint attributes, ref SHFILEINFO info, uint size, uint flags);
}
