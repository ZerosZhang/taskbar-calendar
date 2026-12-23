using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using TaskbarCalendar.Data;
using TaskbarCalendar.Services;

namespace TaskbarCalendar.Views;

/// <summary>
/// 管理窗口：只保留「关于」，事项与同步都搬到了轻量面板和时光序。
/// </summary>
public partial class MainWindow : Window
{
    private readonly ReviewDatabase ReviewDatabase;

    private readonly ReviewSyncService ReviewService;

    private readonly SgxSyncService? SyncService;

    /// <summary>
    /// 初始化时回填勾选状态，避免触发 Checked/Unchecked 事件去改文件。
    /// </summary>
    private bool IsLoading;

    public MainWindow(ReviewDatabase _review_database, ReviewSyncService _review_service, SgxSyncService? _sync_service = null)
    {
        ReviewDatabase = _review_database;
        ReviewService = _review_service;
        SyncService = _sync_service;

        IsLoading = true;
        InitializeComponent();

        StartupCheck.IsChecked = StartupShortcut.IsEnabled;
        IsLoading = false;

        DataDirectoryText.Text = GetRelativeDataDirectory();
        DataDirectoryText.ToolTip = AppPaths.DataDirectory;

        string _version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        AboutVersionText.Text = $"版本 v{_version}";

        ReviewTagBox.Text = ReviewService.Tag;
        UpdateVaultText();
        UpdateReviewHint("尚未导入复习备忘");
    }

    private void UpdateVaultText()
    {
        string _vault = ReviewService.VaultPath;
        ReviewVaultText.Text = string.IsNullOrWhiteSpace(_vault) ? "未选择" : _vault;
        ReviewVaultText.ToolTip = string.IsNullOrWhiteSpace(_vault) ? null : _vault;
    }

    private void UpdateReviewHint(string? _message = null)
    {
        string _state = $"本地 {ReviewDatabase.CountActive()} 条知识点";
        DateOnly? _last_sync = ReviewService.LastSyncDate;
        _state += _last_sync is null ? " · 尚未同步到时光序" : $" · 上次同步 {_last_sync.Value:yyyy-MM-dd}";
        ReviewHintText.Text = _message is null ? _state : $"{_message}\n{_state}";
    }

    private void ChooseVault_Click(object _sender, RoutedEventArgs _e)
    {
        OpenFolderDialog _dialog = new()
        {
            Title = "选择 Obsidian 仓库"
        };

        string _current = ReviewService.VaultPath;
        if (string.IsNullOrEmpty(_current) is false && Directory.Exists(_current))
        {
            _dialog.InitialDirectory = _current;
        }

        if (_dialog.ShowDialog(this) is not true)
        {
            return;
        }

        ReviewService.SaveVaultConfig(_dialog.FolderName, ReviewTagBox.Text);
        UpdateVaultText();
    }

    private void ReviewTagBox_LostFocus(object _sender, RoutedEventArgs _e)
    {
        if (ReviewService.Tag == ReviewTagBox.Text.Trim().TrimStart('#').Trim())
        {
            return;
        }

        ReviewService.SaveVaultConfig(ReviewService.VaultPath, ReviewTagBox.Text);
        ReviewTagBox.Text = ReviewService.Tag;
    }

    private async void ImportMemo_Click(object _sender, RoutedEventArgs _e)
    {
        string _vault = ReviewService.VaultPath;
        if (string.IsNullOrWhiteSpace(_vault) || Directory.Exists(_vault) is false)
        {
            UpdateReviewHint("请先选择 Obsidian 仓库目录");
            return;
        }

        ReviewService.SaveVaultConfig(_vault, ReviewTagBox.Text);
        ReviewTagBox.Text = ReviewService.Tag;

        ImportMemoButton.IsEnabled = false;
        try
        {
            (bool _ok, string _message) = ReviewService.ImportVault(_vault, ReviewService.Tag);
            UpdateReviewHint(_message);
            if (_ok && SyncService is not null)
            {
                await SyncService.SyncNowAsync();
            }
        }
        finally
        {
            ImportMemoButton.IsEnabled = true;
        }
    }

    private void StartupCheck_Changed(object _sender, RoutedEventArgs _e)
    {
        if (IsLoading)
        {
            return;
        }

        try
        {
            if (StartupCheck.IsChecked is true)
            {
                StartupShortcut.Enable();
                StartupHint.Text = "已在启动文件夹创建快捷方式：" + StartupShortcut.ShortcutPath;
            }
            else
            {
                StartupShortcut.Disable();
                StartupHint.Text = "已移除启动文件夹里的快捷方式";
            }
        }
        catch (Exception _ex)
        {
            AppLog.Write($"设置开机启动失败：{_ex.Message}");
            StartupHint.Text = $"设置失败：{_ex.Message}";

            // - 失败时把勾选状态改回真实状态
            IsLoading = true;
            StartupCheck.IsChecked = StartupShortcut.IsEnabled;
            IsLoading = false;
        }
    }

    private void Header_MouseLeftButtonDown(object _sender, MouseButtonEventArgs _e)
    {
        if (_e.LeftButton is MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OpenDataDirectory_Click(object _sender, RoutedEventArgs _e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            Process.Start("explorer.exe", AppPaths.DataDirectory);
        }
        catch (Exception _ex)
        {
            AppLog.Write($"打开数据目录失败：{_ex.Message}");
        }
    }

    private void Exit_Click(object _sender, RoutedEventArgs _e) => Application.Current.Shutdown();

    private void Close_Click(object _sender, RoutedEventArgs _e) => Close();

    private static string GetRelativeDataDirectory()
    {
        // - 便携模式下数据目录就在程序目录里，显示成相对路径；回退到用户目录时仍是绝对路径
        string _relative = Path.GetRelativePath(AppContext.BaseDirectory, AppPaths.DataDirectory);
        return _relative.StartsWith("..", StringComparison.Ordinal) ? AppPaths.DataDirectory : _relative;
    }
}
