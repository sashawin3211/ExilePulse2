using System.ComponentModel;
using System.Windows;
using ExilePulse2.App.ViewModels;

namespace ExilePulse2.App.Views;

public partial class DashboardWindow : Window
{
    public DashboardViewModel ViewModel { get; }
    public bool AllowRealClose { get; set; }

    public DashboardWindow(DashboardViewModel vm)
    {
        ViewModel = vm;
        DataContext = vm;
        InitializeComponent();

        if (!string.IsNullOrEmpty(vm.PoeSessId))
            PoeSessIdBox.Password = vm.PoeSessId;

        Loaded += (_, _) => ClampToWorkArea();
    }

    public void OpenSettingsTab()
    {
        ViewModel.OpenSettingsTab();
        if (!IsVisible)
            Show();
        WindowState = WindowState.Normal;
        ClampToWorkArea();
        Activate();
    }

    private void ClampToWorkArea()
    {
        var work = SystemParameters.WorkArea;
        if (work.Width > 100 && Width > work.Width - 24)
            Width = Math.Max(MinWidth, work.Width - 24);
        if (work.Height > 100 && Height > work.Height - 24)
            Height = Math.Max(MinHeight, work.Height - 24);
        if (Left + Width > work.Right)
            Left = Math.Max(work.Left, work.Right - Width - 8);
        if (Top + Height > work.Bottom)
            Top = Math.Max(work.Top, work.Bottom - Height - 8);
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.PoeSessId = PoeSessIdBox.Password;
        ViewModel.SaveSettings();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowRealClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }
}
