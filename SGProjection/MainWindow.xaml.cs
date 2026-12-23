using System.IO;
using System.Windows;
using System.Windows.Threading;
using SGProjection.Core.State;

namespace SGProjection;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private ProjectState _state;
    private readonly bool _loadFailed;

    public MainWindow()
    {
        InitializeComponent();
        (_state, _loadFailed) = AppStateStore.Load();
        _saveTimer.Tick += (_, _) => SaveStateImmediately();
        Closing += (_, _) => SaveStateImmediately();
        Loaded += (_, _) =>
        {
            if (_loadFailed)
            {
                MessageBox.Show(this, "保存ファイルを読み込めませんでした。既定値で起動しました。詳細はログを確認してください。", "状態の復元", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            OpenSettingsCanvas();
        };
    }

    private ProjectionTestWindow? _projectionTestWindow;

    private void OpenProjectionTest_Click(object sender, RoutedEventArgs e) => ShowProjectionTestWindow(_state);

    private void ShowProjectionTestWindow(ProjectState state)
    {
        if (_projectionTestWindow is { IsLoaded: true })
        {
            _projectionTestWindow.UpdateProjectState(state);
            _projectionTestWindow.Activate();
            return;
        }

        _projectionTestWindow = new ProjectionTestWindow(state, OnProjectionStateChanged, SaveStateImmediately) { Owner = this };
        _projectionTestWindow.Closed += (_, _) => _projectionTestWindow = null;
        _projectionTestWindow.Show();
    }

    private void OnProjectionStateChanged(ProjectState state)
    {
        _state = state;
        _settingsCanvasWindow?.SetStateFromProjection(state);
        ScheduleSave();
    }

    private void OnStateChanged(ProjectState state)
    {
        _state = state;
        _projectionTestWindow?.UpdateProjectState(state);
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    internal void SaveStateImmediately(ProjectState state)
    {
        _state = state;
        SaveStateImmediately();
    }

    internal void SaveStateImmediately()
    {
        if (Dispatcher.CheckAccess())
        {
            _saveTimer.Stop();
        }

        try
        {
            AppStateStore.Save(_state);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Failed to save project state.", exception);
            if (Dispatcher.CheckAccess())
            {
                MessageBox.Show(this, $"作業状態を保存できませんでした。\n{exception.Message}", "保存エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private SettingsCanvasWindow? _settingsCanvasWindow;

    private void OpenSettingsCanvas_Click(object sender, RoutedEventArgs e) => OpenSettingsCanvas();

    private void OpenSettingsCanvas()
    {
        if (_settingsCanvasWindow is { IsLoaded: true })
        {
            _settingsCanvasWindow.Activate();
            return;
        }

        try
        {
            _settingsCanvasWindow = new SettingsCanvasWindow(
                _state,
                ShowProjectionTestWindow,
                frame => _projectionTestWindow?.UpdateCaptureFrame(frame),
                OnStateChanged);
            _settingsCanvasWindow.Closed += (_, _) => _settingsCanvasWindow = null;
            _settingsCanvasWindow.Show();
        }
        catch (Exception exception)
        {
            _settingsCanvasWindow = null;
            MessageBox.Show(exception.ToString(), "設定画面の起動に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

}