using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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

        if (e.Args.Contains("--studioimagetest"))
        {
            RunImageTest(e.Args);
            return;
        }

        if (e.Args.Contains("--studioimageshot"))
        {
            RunImageShot(e.Args);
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

    private void RunImageTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studioimagetest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("studioimagetest.json");

        Dispatcher.InvokeAsync(() =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            try
            {
                var root = Path.Combine(Path.GetDirectoryName(outputPath)!,
                    "image-test-" + DateTime.Now.ToString("HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
                var dataDir = Path.Combine(root, "data");
                Directory.CreateDirectory(Path.Combine(dataDir, "icons"));
                var packagePath = Path.Combine(dataDir, "compendium.json");
                File.WriteAllText(packagePath, """
                    {"schema":"compendium@1","gamePatch":"image-test","spirits":[
                      {"id":"spirit-1","dexNo":1,"name":"测试","types":["光"],
                       "stats":{"hp":1,"atk":1,"spa":1,"def":1,"spd":1,"spe":1},
                       "assets":{"icon":"icons/1.png"}}],"skills":[],"learnsets":[]}
                    """);

                // 初始 2×2 图标，用于验证替换与恢复。
                StudioImageLibrary.SavePng(CreateTestBitmap(2, 2, transparentBorder: false),
                    Path.Combine(dataDir, "icons", "1.png"));

                var draft = DraftPackage.Load(packagePath);
                var library = new StudioImageLibrary(dataDir, draft);
                var entry = library.Entries.Single();
                var existedBefore = entry.Exists;

                var source = CreateTestBitmap(300, 300, transparentBorder: true);
                var square = StudioImageLibrary.CenterCrop256(source);
                var target = library.Replace(entry, square);
                var replaced = StudioImageLibrary.LoadBitmap(target);
                var alpha = ReadAlpha(replaced);

                var backupExists = Directory.Exists(library.BackupRoot) &&
                                   Directory.GetFiles(library.BackupRoot, "1.png", SearchOption.AllDirectories).Length > 0;
                var restored = library.RestoreLatest(entry);
                var restoredBitmap = StudioImageLibrary.LoadBitmap(entry.FullPath);

                var batchFolder = Path.Combine(root, "batch");
                Directory.CreateDirectory(batchFolder);
                StudioImageLibrary.SavePng(CreateTestBitmap(64, 64, transparentBorder: true),
                    Path.Combine(batchFolder, "1.png"));
                var report = library.BatchImport(batchFolder, null);
                var batchBitmap = StudioImageLibrary.LoadBitmap(entry.FullPath);
                var failureFile = Path.Combine(root, "failures.txt");
                library.ExportFailures(failureFile, report);

                var publishRoot = StudioWorkspace.FindDefault(args);
                var publishLibrary = publishRoot is null
                    ? null
                    : new StudioImageLibrary(
                        Path.GetDirectoryName(StudioWorkspace.Load(publishRoot).DataPath)!,
                        DraftPackage.Load(StudioWorkspace.Load(publishRoot).DataPath));
                var publishEntries = publishLibrary?.Entries.Count ?? 0;
                var publishMissing = publishLibrary?.Entries.Count(e => e.IsMissing) ?? 0;
                var publishLowRes = publishLibrary?.Entries.Count(e => e.IsLowRes) ?? 0;

                var ok = existedBefore
                         && replaced.PixelWidth == 256
                         && replaced.PixelHeight == 256
                         && alpha.cornerAlpha == 0
                         && alpha.centerAlpha == 255
                         && backupExists
                         && restored
                         && restoredBitmap.PixelWidth == 2
                         && restoredBitmap.PixelHeight == 2
                         && report.Succeeded == 1
                         && report.Failures.Count == 0
                         && batchBitmap.PixelWidth == 256
                         && File.Exists(failureFile)
                         && publishEntries >= 600
                         && publishMissing == 0;

                result["dataDir"] = dataDir;
                result["existedBefore"] = existedBefore;
                result["replaced"] = $"{replaced.PixelWidth}×{replaced.PixelHeight}";
                result["cornerAlpha"] = alpha.cornerAlpha;
                result["centerAlpha"] = alpha.centerAlpha;
                result["backupExists"] = backupExists;
                result["restored"] = restored;
                result["restoredSize"] = $"{restoredBitmap.PixelWidth}×{restoredBitmap.PixelHeight}";
                result["batchSucceeded"] = report.Succeeded;
                result["batchFailures"] = report.Failures.Count;
                result["publishEntries"] = publishEntries;
                result["publishMissing"] = publishMissing;
                result["publishLowRes"] = publishLowRes;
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

    private static BitmapSource CreateTestBitmap(int width, int height, bool transparentBorder)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = y * stride + x * 4;
                var border = transparentBorder &&
                             (x < width / 4 || y < height / 4 || x >= width * 3 / 4 || y >= height * 3 / 4);
                pixels[offset] = 40;
                pixels[offset + 1] = 80;
                pixels[offset + 2] = 220;
                pixels[offset + 3] = (byte)(border ? 0 : 255);
            }
        }

        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }

    private static (int cornerAlpha, int centerAlpha) ReadAlpha(BitmapSource source)
    {
        var converted = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        var corner = pixels[3];
        var centerOffset = (converted.PixelHeight / 2) * stride + (converted.PixelWidth / 2) * 4;
        return (corner, pixels[centerOffset + 3]);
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

    private void RunImageShot(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studioimageshot");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("studio-images.png");

        Dispatcher.InvokeAsync(async () =>
        {
            ImageLibraryWindow? window = null;
            try
            {
                var workspaceRoot = StudioWorkspace.FindDefault(args)
                                    ?? throw new InvalidOperationException("未找到工作区，请用 --workspace 指定。");
                var workspace = StudioWorkspace.Load(workspaceRoot);
                var draft = DraftPackage.Load(workspace.DataPath);
                var library = new StudioImageLibrary(Path.GetDirectoryName(workspace.DataPath)!, draft);
                window = new ImageLibraryWindow(library, null)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false
                };
                window.Show();
                await Task.Delay(900);
                window.UpdateLayout();
                window.RenderTo(outputPath);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                try
                {
                    File.WriteAllText(outputPath + ".error.txt", ex.ToString());
                }
                catch
                {
                    // ignored
                }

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
