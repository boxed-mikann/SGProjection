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

    private void RunMorphologyProbe_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = MorphologyProbe.VerifyBlackLineExpansion();
            MessageBox.Show(result, "S4 Morphology検証", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.ToString(), "S4 Morphology検証に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RunScaleProbe_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = ScaleDownsamplingProbe.Verify4kTo1080P();
            MessageBox.Show(result, "S5 4K縮小検証", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.ToString(), "S5 4K縮小検証に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RunStabilityProbe_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await MultithreadStabilityProbe.Verify60SecondsAsync();
            MessageBox.Show(result, "S6 マルチスレッド安定性検証", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.ToString(), "S6 マルチスレッド安定性検証に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        }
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