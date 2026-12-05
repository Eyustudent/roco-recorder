using System.IO;
using System.Text.Json;
using System.Windows;

namespace RocoRecorder.Studio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains("--studiotest"))
        {
            RunSelfTest(e.Args);
            return;
        }

        if (e.Args.Contains("--studioshot"))
        {
            RunShot(e.Args);
            return;
        }

        var window = new StudioWindow();
        MainWindow = window;
        window.Show();
    }

    private void RunSelfTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studiotest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("studiotest.json");

        Dispatcher.InvokeAsync(async () =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            StudioWindow? window = null;
            try
            {
                var workspaceRoot = StudioWorkspace.FindDefault(args)
                                    ?? throw new InvalidOperationException("未找到工作区，请用 --workspace 指定。");

                window = new StudioWindow
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                window.LoadWorkspace(workspaceRoot);
                window.Show();
                await Task.Delay(700);
                window.SetPreviewSize(1100, 760);
                await Task.Delay(350);
                window.UpdateLayout();

                var species = window.TreeSpeciesCountForTest;
                var mode1100 = window.PreviewModeForTest;
                var cards1100 = window.PreviewCardCountForTest;
                var selected = window.SelectedNameForTest;
                var version = window.DataVersionForTest;

                window.SetPreviewSize(980, 620);
                await Task.Delay(350);
                window.UpdateLayout();
                var mode980 = window.PreviewModeForTest;
                var cards980 = window.PreviewCardCountForTest;

                var ok = species >= 460
                         && species <= 700
                         && mode1100 == "canvas"
                         && cards1100 >= 6
                         && selected.Length > 0
                         && mode980 == "flow"
                         && cards980 >= 6
                         && !string.IsNullOrWhiteSpace(version);

                result["workspace"] = workspaceRoot;
                result["species"] = species;
                result["mode1100"] = mode1100;
                result["cards1100"] = cards1100;
                result["selected"] = selected;
                result["mode980"] = mode980;
                result["cards980"] = cards980;
                result["dataVersion"] = version;
                result["wroteFiles"] = false;
                result["ok"] = ok;
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                result["error"] = ex.ToString();
            }
            finally
            {
                try
                {
                    window?.Close();
                }
                catch
                {
                    // ignored
                }

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath,
                        JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    private void RunShot(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studioshot");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("studio.png");
        var width = args.Any(a => a.Equals("980", StringComparison.Ordinal)) ? 980d : 1100d;
        var height = width == 980d ? 620d : 760d;

        Dispatcher.InvokeAsync(async () =>
        {
            StudioWindow? window = null;
            try
            {
                var workspaceRoot = StudioWorkspace.FindDefault(args)
                                    ?? throw new InvalidOperationException("未找到工作区，请用 --workspace 指定。");
                window = new StudioWindow
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                window.LoadWorkspace(workspaceRoot);
                window.Show();
                await Task.Delay(700);
                window.SetPreviewSize(width, height);
                await Task.Delay(350);
                window.RenderTo(outputPath);
                Shutdown(0);
            }
            catch
            {
                Shutdown(1);
            }
            finally
            {
                try
                {
                    window?.Close();
                }
                catch
                {
                    // ignored
                }
            }
        });
    }
}
