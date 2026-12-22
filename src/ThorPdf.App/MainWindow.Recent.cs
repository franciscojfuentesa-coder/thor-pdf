using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ThorPdf.App;

/// <summary>Archivos recientes de la pantalla de inicio y archivos que llegan desde otra ventana de THOR.</summary>
public partial class MainWindow
{
    private int _recentVersion;

    private void InitRecent()
    {
        RecentFiles.Changed += () => Dispatcher.InvokeAsync(RefreshRecent);
        RefreshRecent();
    }

    private void RefreshRecent()
    {
        int version = ++_recentVersion;
        bool enabled = RecentFiles.Enabled;
        var items = RecentFiles.Items.ToList();
        RecentList.ItemsSource = items;
        RecentList.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentEmptyText.Visibility = items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        RecentEmptyText.Text = enabled
            ? L.T("Los PDF que abra aparecerán aquí.")
            : L.T("THOR no está recordando los archivos que abre. Puede activarlo cuando quiera.");
        RecentClearButton.Visibility = enabled && items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentEnableButton.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;

        // Comprobar si siguen existiendo sin bloquear la ventana (una unidad USB o de red puede tardar).
        _ = Task.Run(() =>
        {
            var exists = items.Select(i => { try { return File.Exists(i.Path); } catch (Exception) { return false; } }).ToList();
            Dispatcher.InvokeAsync(() =>
            {
                if (version != _recentVersion) return;
                for (int i = 0; i < items.Count; i++) items[i].Exists = exists[i];
            });
        });
    }

    private static RecentEntry? EntryOf(object sender) => (sender as FrameworkElement)?.DataContext as RecentEntry;

    private async void RecentOpen_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not { } entry) return;
        if (!File.Exists(entry.Path))
        {
            entry.Exists = false;
            StatusText.Text = L.F($"«{entry.Name}» ya no está en esa ubicación. Puede quitarlo de la lista.");
            return;
        }
        await OpenFileAsync(entry.Path);
    }

    private void RecentReveal_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not { } entry) return;
        if (!File.Exists(entry.Path))
        {
            entry.Exists = false;
            StatusText.Text = L.F($"«{entry.Name}» ya no está en esa ubicación.");
            return;
        }
        // El Explorador se abre con el archivo seleccionado; la ruta va como argumento separado, sin shell.
        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        start.ArgumentList.Add("/select," + entry.Path);
        try { Process.Start(start)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception ex) { StatusText.Text = L.T("No se pudo abrir la carpeta: ") + ex.Message; }
    }

    private void RecentRemove_Click(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not { } entry) return;
        RecentFiles.Remove(entry.Path);
        StatusText.Text = L.F($"«{entry.Name}» se quitó de los recientes.");
    }

    private void RecentClear_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, L.T("¿Borrar la lista de archivos recientes de este equipo?\n\nLos archivos no se borran; solo la lista."),
                L.T("Archivos recientes"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }
        RecentFiles.Clear();
        StatusText.Text = L.T("Lista de archivos recientes borrada.");
    }

    private void RecentDisable_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, L.T("THOR dejará de recordar los PDF que abra y borrará la lista actual.\n\nPuede volver a activarlo desde la pantalla de inicio."),
                L.T("Archivos recientes"), MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
        {
            return;
        }
        RecentFiles.SetEnabled(false);
        StatusText.Text = L.T("THOR ya no recuerda los archivos que abre.");
    }

    private void RecentEnable_Click(object sender, RoutedEventArgs e)
    {
        RecentFiles.SetEnabled(true);
        StatusText.Text = L.T("Archivos recientes activados: solo se guardan en este equipo.");
    }

    /// <summary>
    /// Pantalla de inicio (recientes, abrir, accesos): sin documentos, o al pulsar «+» (Ctrl+T) aunque haya pestañas
    /// abiertas, como la pestaña nueva de un navegador. Elegir una pestaña vuelve a su documento.
    /// </summary>
    private void UpdateHomeVisibility()
    {
        bool home = _documents.Count == 0 || Tabs.SelectedItem is null;
        Tabs.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        EmptyState.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NewTab_Click(object sender, RoutedEventArgs e) => ShowHome();

    private void ShowHome()
    {
        if (InFormReview) ExitFormReview();
        if (InTextEdit) EndTextEdit(askToApply: false);
        if (InImageEdit) EndImageEdit();
        Tabs.SelectedItem = null;
        UpdateHomeVisibility();
        UpdateToolbar();
        RefreshRecent();
        StatusText.Text = _documents.Count > 0
            ? L.T("Inicio: abra un reciente u otro PDF. Sus documentos siguen en las pestañas de arriba.")
            : L.T("Listo. Abra un PDF con Ctrl+O o arrástrelo a la ventana.");
    }

    /// <summary>PDF abiertos con doble clic mientras THOR ya estaba abierto: pestañas nuevas en esta ventana.</summary>
    internal async void OpenFromOtherInstance(IReadOnlyList<string> paths)
    {
        BringToFront();
        foreach (string path in paths) await OpenFileAsync(path);
    }

    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) SetForegroundWindow(handle);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
