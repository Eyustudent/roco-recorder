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

        if (e.Args.Contains("--studiodialogtest"))
        {
            RunDialogTest(e.Args);
            return;
        }

        if (e.Args.Contains("--studioshot"))
        {
            RunShot(e.Args);
            return;
        }

        if (e.Args.Contains("--studioapplytest"))
        {
            RunApplyTest(e.Args);
            return;
        }

        var window = new StudioWindow();
        MainWindow = window;
        window.Show();
    }

    private void RunApplyTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studioapplytest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("studioapplytest.json");

        Dispatcher.InvokeAsync(() =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            try
            {
                var workspaceRoot = StudioWorkspace.FindDefault(args)
                                    ?? throw new InvalidOperationException("未找到工作区，请用 --workspace 指定。");
                var source = Path.Combine(workspaceRoot, "data", "compendium.json");
                var testRoot = Path.Combine(workspaceRoot, "..",
                    "applytest-" + DateTime.Now.ToString("HHmmss"));
                testRoot = Path.GetFullPath(testRoot);
                Directory.CreateDirectory(testRoot);
                var target = Path.Combine(testRoot, "compendium.json");
                File.Copy(source, target, overwrite: true);
                var sourceTime = File.GetLastWriteTimeUtc(source);

                var draft = DraftPackage.Load(target);
                var spirit = draft.Spirits.First(item => item.IsSpecies);
                var original = spirit.Name;
                spirit.Name = original + "·应用测试";
                var backup = draft.ApplyTo(target);
                var reloaded = DraftPackage.Load(target);
                var applied = reloaded.Spirits.First(item => item.Id == spirit.Id).Name;
                var backupExists = File.Exists(backup);
                var tempGone = !File.Exists(target + ".tmp");
                var sourceUntouched = File.GetLastWriteTimeUtc(source) == sourceTime;

                var ok = applied == original + "·应用测试"
                         && backupExists
                         && tempGone
                         && sourceUntouched;
                result["target"] = target;
                result["backup"] = backup;
                result["applied"] = applied;
                result["backupExists"] = backupExists;
                result["tempGone"] = tempGone;
                result["sourceUntouched"] = sourceUntouched;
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
                var draftSpirits = window.DraftSpiritCountForTest;
                var edit = window.RunDraftEditSelfTest();
                await Task.Delay(250);
                window.UpdateLayout();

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
                         && !string.IsNullOrWhiteSpace(version)
                         && draftSpirits >= 600
                         && edit == "before=迪莫;edited=迪莫·测试;undo=迪莫";

                result["workspace"] = workspaceRoot;
                result["species"] = species;
                result["draftSpirits"] = draftSpirits;
                result["draftEdit"] = edit;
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

    private void RunDialogTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studiodialogtest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("studiodialogtest.json");

        Dispatcher.InvokeAsync(async () =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            try
            {
                var workspaceRoot = StudioWorkspace.FindDefault(args)
                                    ?? throw new InvalidOperationException("未找到工作区，请用 --workspace 指定。");
                var draft = DraftPackage.Load(Path.Combine(workspaceRoot, "data", "compendium.json"));
                var spirit = draft.Spirits.First(item => item.IsSpecies);
                var cases = new (string Name, Func<Window> Factory)[]
                {
                    ("spiritEditor", () => new SpiritEditorWindow(draft, spirit)),
                    ("learnsetEditor", () => new LearnsetEditorWindow(draft, spirit)),
                    ("skillLibrary", () => new SkillLibraryWindow(draft)),
                };

                var ok = true;
                foreach (var (name, factory) in cases)
                {
                    Window? window = null;
                    try
                    {
                        window = factory();
                        window.WindowStartupLocation = WindowStartupLocation.Manual;
                        window.Left = -4000;
                        window.Top = -4000;
                        window.ShowInTaskbar = false;
                        window.Show();
                        await Task.Delay(250);
                        window.UpdateLayout();
                        result[name] = "opened";
                    }
                    catch (Exception ex)
                    {
                        ok = false;
                        result[name] = ex.GetType().Name + ": " + ex.Message;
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
                }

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
