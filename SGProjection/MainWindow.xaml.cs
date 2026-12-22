using System.Windows;
using SGProjection.Spike;

namespace SGProjection;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void OpenSwapChainProbe_Click(object sender, RoutedEventArgs e)
    {
        var probeWindow = new SwapChainProbeWindow { Owner = this };
        probeWindow.Show();
    }

    private void OpenWgcProbe_Click(object sender, RoutedEventArgs e)
    {
        var probeWindow = new WgcCaptureProbeWindow { Owner = this };
        probeWindow.Show();
    }

    private void RunDirect2DProbe_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = Direct2DTransformProbe.VerifyFourCornerMapping();
            MessageBox.Show(
                result,
                "S1 四隅射影検証",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                exception.Message,
                "S1 四隅射影検証に失敗しました",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}