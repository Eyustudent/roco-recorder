using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RocoRecorder.Compendium;
using RocoRecorder.Data;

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

        if (e.Args.Contains("--studionewspirittest"))
        {
            RunNewSpiritTest(e.Args);
            return;
        }

        if (e.Args.Contains("--studiotheme"))
        {
            RunThemeTest(e.Args);
            return;
        }

        if (e.Args.Contains("--studiothemeshot"))
        {
            RunThemeShot(e.Args);
            return;
        }

        if (e.Args.Contains("--studiolayouttest"))
        {
            RunLayoutTest(e.Args);
            return;
        }

        if (e.Args.Contains("--newelementshot"))
        {
            RunNewElementShot(e.Args);
            return;
        }

        if (e.Args.Contains("--colorpickertest"))
        {
            RunColorPickerTest(e.Args);
            return;
        }

        if (e.Args.Contains("--studiolayoutshot"))
        {
            RunLayoutShot(e.Args);
            return;
        }

        if (e.Args.Contains("--studioimageshot"))
        {
            RunImageShot(e.Args);
            return;
        }

        if (e.Args.Contains("--shelltest"))
        {
            RunShellTest(e.Args);
            return;
        }

        var window = new StudioShellWindow(e.Args);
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

    private void RunNewSpiritTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studionewspirittest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("studionewspirittest.json");

        Dispatcher.InvokeAsync(() =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            StudioWindow? window = null;
            try
            {
                var workspaceRoot = StudioWorkspace.FindDefault(args)
                                    ?? throw new InvalidOperationException("未找到工作区");
                var testRoot = Path.Combine(workspaceRoot, "..",
                    "newspirit-test-" + DateTime.Now.ToString("HHmmss"));
                testRoot = Path.GetFullPath(testRoot);
                Directory.CreateDirectory(Path.Combine(testRoot, "data"));
                Directory.CreateDirectory(Path.Combine(testRoot, "ui"));
                var dataTarget = Path.Combine(testRoot, "data", "compendium.json");
                File.Copy(Path.Combine(workspaceRoot, "data", "compendium.json"), dataTarget, true);
                foreach (var file in Directory.Exists(Path.Combine(workspaceRoot, "ui"))
                             ? Directory.GetFiles(Path.Combine(workspaceRoot, "ui"))
                             : [])
                {
                    File.Copy(file, Path.Combine(testRoot, "ui", Path.GetFileName(file)), true);
                }

                window = new StudioWindow();
                window.LoadWorkspace(testRoot);
                var before = window.DraftSpiritCountForTest;
                var sourceIcon = Path.Combine(workspaceRoot, "data", "icons", "1.png");
                var id = window.AddSpiritForTest(
                    "测试精灵",
                    999,
                    ["光", "草"],
                    new SpiritStats(120, 90, 80, 100, 95, 110),
                    "新增精灵自检",
                    sourceIcon);
                var iconPath = Path.Combine(testRoot, "data", "icons", id + ".png");
                var icon = File.Exists(iconPath) ? StudioImageLibrary.LoadBitmap(iconPath) : null;

                var jsonHash = Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(dataTarget)));
                var originalHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    File.ReadAllBytes(Path.Combine(workspaceRoot, "data", "compendium.json"))));

                var ok = before == 621
                         && window.DraftSpiritCountForTest == before + 1
                         && window.SelectedNameForTest == "测试精灵"
                         && icon is { PixelWidth: 256, PixelHeight: 256 }
                         && jsonHash == originalHash;
                result["workspace"] = testRoot;
                result["before"] = before;
                result["after"] = window.DraftSpiritCountForTest;
                result["newId"] = id;
                result["selected"] = window.SelectedNameForTest;
                result["icon"] = icon is null ? "missing" : $"{icon.PixelWidth}×{icon.PixelHeight}";
                result["workspaceJsonUnchanged"] = jsonHash == originalHash;
                result["ok"] = ok;
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                result["error"] = ex.ToString();
            }
            finally
            {
                File.WriteAllText(outputPath, JsonSerializer.Serialize(result,
                    new JsonSerializerOptions { WriteIndented = true }));
                try
                {
                    window?.Close();
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    private void RunThemeTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studiotheme");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("studiotheme.json");

        Dispatcher.InvokeAsync(() =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            StudioWindow? window = null;
            try
            {
                var workspaceRoot = StudioWorkspace.FindDefault(args)
                                    ?? throw new InvalidOperationException("未找到工作区");
                var testRoot = Path.Combine(workspaceRoot, "..",
                    "theme-test-" + DateTime.Now.ToString("HHmmss"));
                testRoot = Path.GetFullPath(testRoot);
                Directory.CreateDirectory(testRoot);

                window = new StudioWindow();
                window.LoadWorkspace(workspaceRoot);
                var theme = ThemeConfig.Defaults();
                theme.Colors["accent"] = "#FF0000";
                theme.Radii["card"] = 20;
                theme.Fonts["heroName"] = 40;
                theme.Elements.Colors["buttonBackground"] = "#123456";
                theme.Elements.Colors["radarValueHp"] = "#112233";
                theme.Elements.Colors["radarValueAtk"] = "#445566";
                theme.Elements.Numbers["radarWidth"] = 500;
                theme.Elements.Flags["radarShowValues"] = false;
                window.ApplyThemeForTest(theme);

                var themePath = Path.Combine(testRoot, "theme.json");
                var backup = window.SaveThemeForTest(themePath, theme);
                var loaded = ThemeStore.Load(themePath);
                var accentOk = CompendiumTheme.TryColor(loaded.Colors["accent"], out var accentColor)
                               && accentColor == Colors.Red;
                var buttonOk = window.ElementButtonBackgroundForTest == Color.FromRgb(0x12, 0x34, 0x56);
                var radarOk = Math.Abs(window.ElementRadarWidthForTest - 500) < 0.01
                              && !window.ElementShowValuesForTest
                              && window.RadarHitTestForTest;
                var radarColorsOk = window.RadarValueColorForTest(0) == Color.FromRgb(0x11, 0x22, 0x33)
                                    && window.RadarValueColorForTest(1) == Color.FromRgb(0x44, 0x55, 0x66);
                var ok = window.CardRadiusForTest == "20"
                         && Math.Abs(window.HeroNameFontForTest - 40) < 0.01
                         && loaded.Radii["card"] == 20
                         && loaded.Fonts["heroName"] == 40
                         && accentOk
                         && buttonOk
                         && radarOk
                         && radarColorsOk;
                result["themePath"] = themePath;
                result["backup"] = backup;
                result["cardRadius"] = window.CardRadiusForTest;
                result["heroFont"] = window.HeroNameFontForTest;
                result["accent"] = loaded.Colors["accent"];
                result["buttonOk"] = buttonOk;
                result["radarOk"] = radarOk;
                result["radarColorsOk"] = radarColorsOk;
                result["ok"] = ok;
                window.ApplyThemeForTest(ThemeConfig.Defaults());
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                result["error"] = ex.ToString();
            }
            finally
            {
                File.WriteAllText(outputPath, JsonSerializer.Serialize(result,
                    new JsonSerializerOptions { WriteIndented = true }));
                try
                {
                    window?.Close();
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    private void RunThemeShot(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studiothemeshot");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("theme.png");

        Dispatcher.InvokeAsync(async () =>
        {
            ThemeEditorWindow? window = null;
            try
            {
                window = new ThemeEditorWindow(
                    ThemeStore.Load(),
                    _ => { },
                    _ => "")
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                window.Show();
                await Task.Delay(700);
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

    private void RunLayoutTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studiolayouttest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("studiolayouttest.json");

        Dispatcher.InvokeAsync(async () =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            LayoutEditorWindow? window = null;
            try
            {
                var workspaceRoot = StudioWorkspace.FindDefault(args)
                                    ?? throw new InvalidOperationException("未找到工作区");
                var workspace = StudioWorkspace.Load(workspaceRoot);
                var testRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(outputPath)!,
                    "layout-test-" + DateTime.Now.ToString("HHmmss")));
                var layoutPath = Path.Combine(testRoot, "ui", "layout.json");

                window = new LayoutEditorWindow(workspace, layoutPath)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                window.Show();
                await Task.Delay(700);
                window.SetPageForTest("detail");

                window.SelectForTest("hero");
                window.ApplyRectForTest("hero", 400, 8, 480, 640);
                var moved = window.RectForTest("hero");
                window.ApplyRectForTest("hero", -20, 8, 100, 100);
                var clamped = window.RectForTest("hero");
                window.UndoForTest();
                var undone = window.RectForTest("hero");

                var heroVisibleAfterApply = window.ApplyHeroInspectorForTest(420, false);
                var heroAfterApply = window.HeroRectForTest();

                window.MoveElementForTest("hero", "radar", 40, 20);
                var elementOffset = window.ElementOffsetForTest("hero", "radar");
                var radarTransform = window.RadarTransformForTest;
                window.RotateRadarForTest(30);
                var radarRotated = window.RadarTransformForTest;
                window.ScaleRadarForTest(1.3);
                var radarScaled = window.RadarTransformForTest;
                window.AddCustomForTest(new LayoutItem
                {
                    Id = "custom-selftest",
                    Kind = "text",
                    Text = "自检元素",
                    X = 60,
                    Y = 60,
                    W = 180,
                    H = 48,
                    Z = 20,
                });
                var customVisuals = window.CustomVisualCountForTest;
                var customDeleted = window.DeleteCustomForTest("custom-selftest");
                var customVisualsAfter = window.CustomVisualCountForTest;
                var selectedElement = window.SelectedElementForTest;
                var elementTargets = new[] { "radar", "prev", "next", "name", "description" }
                    .All(element => window.HasElementTargetForTest("hero", element));

                window.SetModeForTest(true);
                var flowMode = window.ModeForTest;
                var flowRadar = window.RadarTransformForTest;
                window.SetModeForTest(false);
                var canvasMode = window.ModeForTest;

                var savedPath = window.SaveForTest();
                var saved = File.Exists(savedPath) ? LayoutStore.Load(savedPath) : null;
                var savedHero = saved?.Find("hero");
                var savedElement = saved?.FindElement("hero", "radar");
                var reloadedSchema = saved?.SchemaName;
                window.SetPageForTest("list");
                window.RefreshForTest();
                var listPage = window.PageForTest;
                var listRect = window.RectForTest("list");
                window.SetPageForTest("detail");
                window.RefreshForTest();
                var detailPage = window.PageForTest;
                for (var i = 0; i < 55; i++)
                {
                    window.PushUndoForTest();
                }
                var undoCap = window.UndoDepthForTest;
                var ok = moved == "400,8,480,640,z1"
                         && clamped == "0,8,320,240,z1"
                         && undone == "400,8,480,640,z1"
                         && heroVisibleAfterApply
                         && heroAfterApply == "400,8,480,420,z1"
                         && flowMode == "flow"
                         && flowRadar == "none"
                         && canvasMode == "canvas"
                         && savedHero is { X: 400, Y: 8, W: 480, H: 420 }
                         && elementOffset == "40,20"
                         && savedElement is { X: 40, Y: 20 }
                         && radarTransform == "40,20;0;1"
                         && radarRotated == "40,20;30;1"
                         && radarScaled == "40,20;30;1.3"
                         && customVisuals == 1
                         && customDeleted
                         && customVisualsAfter == 0
                         && selectedElement == "hero/radar"
                         && elementTargets
                         && window.UndoDepthForTest >= 1
                         && listPage == "list"
                         && listRect.StartsWith("0,0", StringComparison.Ordinal)
                         && detailPage == "detail"
                         && undoCap == 50
                         && reloadedSchema == LayoutDocument.Schema;

                result["layoutPath"] = savedPath;
                result["moved"] = moved;
                result["clamped"] = clamped;
                result["undone"] = undone;
                result["heroVisibleAfterApply"] = heroVisibleAfterApply;
                result["heroAfterApply"] = heroAfterApply;
                result["flowMode"] = flowMode;
                result["flowRadar"] = flowRadar;
                result["canvasMode"] = canvasMode;
                result["savedHero"] = savedHero is null
                    ? ""
                    : $"{savedHero.X:0},{savedHero.Y:0},{savedHero.W:0},{savedHero.H:0}";
                result["elementOffset"] = elementOffset;
                result["savedElement"] = savedElement is null ? "" : $"{savedElement.X:0},{savedElement.Y:0}";
                result["reloadSchema"] = reloadedSchema ?? "";
                result["selectedElement"] = selectedElement;
                result["radarTransform"] = radarTransform;
                result["radarRotated"] = radarRotated;
                result["radarScaled"] = radarScaled;
                result["customVisuals"] = customVisuals;
                result["customDeleted"] = customDeleted;
                result["customVisualsAfter"] = customVisualsAfter;
                result["elementTargets"] = elementTargets;
                result["undoDepth"] = window.UndoDepthForTest;
                result["undoCap"] = undoCap;
                result["listPage"] = listPage;
                result["listRect"] = listRect;
                result["detailPage"] = detailPage;
                result["cardListWidth"] = window.CardListWidthForTest;
                result["firstItemWidth"] = window.FirstItemWidthForTest;
                result["ok"] = ok;
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                result["error"] = ex.ToString();
            }
            finally
            {
                File.WriteAllText(outputPath, JsonSerializer.Serialize(result,
                    new JsonSerializerOptions { WriteIndented = true }));
                try
                {
                    window?.Close();
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    private void RunNewElementShot(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--newelementshot");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("newelement.png");

        Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var window = new NewElementWindow
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                window.Show();
                await Task.Delay(400);
                window.RenderTo(outputPath);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                File.WriteAllText(outputPath + ".error.txt", ex.ToString());
                Shutdown(1);
            }
        });
    }

    private void RunColorPickerTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--colorpickertest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("colorpicker.png");

        Dispatcher.InvokeAsync(async () =>
        {
            ColorPickerWindow? window = null;
            try
            {
                window = new ColorPickerWindow(System.Windows.Media.Color.FromRgb(0xE8, 0x89, 0x3C))
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                window.Show();
                await Task.Delay(400);
                window.RenderTo(outputPath);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                File.WriteAllText(outputPath + ".error.txt", ex.ToString());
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

    private void RunLayoutShot(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--studiolayoutshot");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("layout.png");

        Dispatcher.InvokeAsync(async () =>
        {
            LayoutEditorWindow? window = null;
            try
            {
                var workspaceRoot = StudioWorkspace.FindDefault(args)
                                    ?? throw new InvalidOperationException("未找到工作区");
                var workspace = StudioWorkspace.Load(workspaceRoot);
                window = new LayoutEditorWindow(workspace)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                window.Show();
                await Task.Delay(700);
                var detail = args.Contains("detail:1");
                window.SetPageForTest(detail ? "detail" : "list");
                window.SelectForTest(detail ? "hero" : "list");
                if (args.Contains("resize:1"))
                {
                    window.SelectForTest("hero");
                    window.ApplyRectForTest("hero", 96, 260, 500, 420);
                }

                if (args.Contains("theme:radar"))
                {
                    window.SelectThemeForTest("radar");
                }
                if (args.Contains("move:1"))
                {
                    window.MoveCardForTest(detail ? "hero" : "list", 96, 260);
                    if (args.Contains("element:1"))
                    {
                        window.MoveElementForTest("hero", "radar", 40, 24);
                    }
                }
                window.RenderTo(outputPath);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                File.WriteAllText(outputPath + ".error.txt", ex.ToString());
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

    private void RunShellTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--shelltest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("shelltest.json");

        Dispatcher.InvokeAsync(async () =>
        {
            StudioShellWindow? shell = null;
            var result = new Dictionary<string, object?>();
            var code = 1;
            try
            {
                shell = new StudioShellWindow(args)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                shell.Show();
                await Task.Delay(1600);
                var designTab = shell.ActiveTabForTest;
                var designBounds = shell.ActiveChildBoundsForTest;
                var designVisible = shell.ActiveChildVisibleForTest;

                shell.SwitchForTest("data");
                await Task.Delay(1400);
                var dataTab = shell.ActiveTabForTest;
                var dataBounds = shell.ActiveChildBoundsForTest;
                var dataVisible = shell.ActiveChildVisibleForTest;

                shell.SwitchForTest("images");
                await Task.Delay(900);
                var imageVisible = shell.ActiveChildVisibleForTest;

                shell.SwitchForTest("theme");
                await Task.Delay(900);
                var themeVisible = shell.ActiveChildVisibleForTest;

                shell.SwitchForTest("design");
                await Task.Delay(600);
                var children = shell.ChildCountForTest;

                var ok = designTab == "design" && designVisible && designBounds.Width > 800 && designBounds.Height > 500
                         && dataTab == "data" && dataVisible && dataBounds.Width > 800
                         && imageVisible && themeVisible && children >= 4
                         && shell.ActiveTabForTest == "design";
                result["designTab"] = designTab;
                result["designVisible"] = designVisible;
                result["designBounds"] = $"{designBounds.Width:0}x{designBounds.Height:0}";
                result["dataTab"] = dataTab;
                result["dataVisible"] = dataVisible;
                result["imageVisible"] = imageVisible;
                result["themeVisible"] = themeVisible;
                result["childCount"] = children;
                result["ok"] = ok;
                code = ok ? 0 : 2;
            }
            catch (Exception ex)
            {
                result["error"] = ex.ToString();
            }
            finally
            {
                File.WriteAllText(outputPath,
                    JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                try
                {
                    shell?.Close();
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }
}
