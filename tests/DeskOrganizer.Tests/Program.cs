using System.Diagnostics;
using DeskOrganizer.Models;
using DeskOrganizer.Services;
using Windows.Storage;

namespace DeskOrganizer.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    public static async Task<int> Main()
    {
        Console.WriteLine("=== DeskOrganizer Automated Test Suite ===");

        await RunTest("PresetService: Save, Overwrite, Delete", TestPresetService);
        await RunTest("SearchService: Subfolder, Regex, AllTabs, Hidden", TestSearchServiceAsync);
        await RunTest("DragDropService: VirtualGroup & FolderPortal Drop", TestDragDropServiceAsync);
        await RunTest("FolderWatcherService: Debounced File Creation", TestFolderWatcherAsync);
        await RunTest("ConfigService: Load, Clone & JSON Export/Import", TestConfigAndStyleClone);
        await RunTest("Model3DPreviewService: Parse & Render STL/OBJ", TestModel3DPreview);
        await RunTest("PanelStyleConfig: Arrangement, Alignment & Freeform Stress", TestArrangementAndTransparentStress);

        Console.WriteLine($"\nSummary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static async Task RunTest(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static Task TestPresetService()
    {
        var config = new AppConfig();
        var savedCount = 0;
        var svc = new PresetService(config, () => savedCount++);

        var style = new PanelStyleConfig { InfillColor = "#112233", CornerRadius = 18 };
        svc.SavePreset("Ocean", style);
        Assert(svc.Presets.Count == 1, "Expected 1 preset");
        Assert(savedCount == 1, "Expected Save callback");

        style.CornerRadius = 4; // Mutate original; preset must be cloned
        Assert(svc.Presets[0].Style.CornerRadius == 18, "Preset should be isolated clone");

        svc.SavePreset("ocean", new PanelStyleConfig { CornerRadius = 22 });
        Assert(svc.Presets.Count == 1 && svc.Presets[0].Style.CornerRadius == 22, "Case-insensitive overwrite failed");

        svc.DeletePreset("OCEAN");
        Assert(svc.Presets.Count == 0, "DeletePreset failed");
        return Task.CompletedTask;
    }

    private static async Task TestSearchServiceAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "DeskOrgTest_Search_" + Guid.NewGuid().ToString("N"));
        var subDir = Path.Combine(tempDir, "Projects", "Alpha");
        Directory.CreateDirectory(subDir);

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "root_note.txt"), "hi");
            File.WriteAllText(Path.Combine(subDir, "report_42.txt"), "hi");
            var hiddenFile = Path.Combine(subDir, "secret_hidden.txt");
            File.WriteAllText(hiddenFile, "hi");
            File.SetAttributes(hiddenFile, System.IO.FileAttributes.Hidden);

            var panel = new PanelConfig
            {
                Style = new PanelStyleConfig { ShowHiddenFiles = false, ShowFileExtensions = true },
                Tabs =
                [
                    new TabConfig { Title = "Root", TabType = TabType.FolderPortal, FolderPath = tempDir },
                    new TabConfig
                    {
                        Title = "Links",
                        TabType = TabType.VirtualGroup,
                        Items = [new FrameItem { DisplayName = "report_virtual", Path = @"C:\dummy\report_virtual.url" }]
                    }
                ]
            };

            var svc = new SearchService();

            // 1. Subfolder match
            var r1 = await svc.SearchAsync(panel, 0, "report_42", searchAllTabs: false, useRegex: false, CancellationToken.None);
            Assert(r1.Count == 1, $"Expected 1 subfolder match, got {r1.Count}");
            Assert(r1[0].RelativePathSubtitle == @"Projects\Alpha", $"Unexpected subtitle: {r1[0].RelativePathSubtitle}");

            // 2. Folder name match
            var rFolder = await svc.SearchAsync(panel, 0, "Alpha", searchAllTabs: false, useRegex: false, CancellationToken.None);
            Assert(rFolder.Count == 1 && rFolder[0].IsFolder, "Expected to find subfolder Alpha");

            // 3. Hidden file excluded by default
            var rHidden = await svc.SearchAsync(panel, 0, "secret_hidden", searchAllTabs: false, useRegex: false, CancellationToken.None);
            Assert(rHidden.Count == 0, "Hidden file should be excluded when ShowHiddenFiles=false");

            // 4. Regex + AllTabs
            var rAll = await svc.SearchAsync(panel, 0, @"^report_(\d+|virtual)", searchAllTabs: true, useRegex: true, CancellationToken.None);
            Assert(rAll.Count == 2, $"Expected 2 matches across all tabs, got {rAll.Count}");

            // 5. Incomplete regex doesn't throw
            var rBad = await svc.SearchAsync(panel, 0, "[unclosed", searchAllTabs: false, useRegex: true, CancellationToken.None);
            Assert(rBad.Count == 0, "Invalid regex should safely return 0");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task TestDragDropServiceAsync()
    {
        var srcDir = Path.Combine(Path.GetTempPath(), "DeskOrgTest_Src_" + Guid.NewGuid().ToString("N"));
        var destDir = Path.Combine(Path.GetTempPath(), "DeskOrgTest_Dest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(destDir);

        try
        {
            var srcFile = Path.Combine(srcDir, "sample.txt");
            File.WriteAllText(srcFile, "hello");
            var storageItems = await DragDropService.ResolveStorageItemsAsync([srcFile]);
            Assert(storageItems.Count == 1, "ResolveStorageItemsAsync should return 1 item");

            var svc = new DragDropService();

            // 1. Drop into VirtualGroup
            var vTab = new TabConfig { TabType = TabType.VirtualGroup };
            var added = await svc.DropIntoTabAsync(vTab, null, storageItems);
            Assert(added && vTab.Items.Count == 1, "VirtualGroup drop should add 1 item");

            // Duplicate drop ignored
            var dup = await svc.DropIntoTabAsync(vTab, null, storageItems);
            Assert(!dup && vTab.Items.Count == 1, "VirtualGroup should deduplicate");

            // 2. Drop into FolderPortal (moves on same drive when no modifier key is pressed)
            var fTab = new TabConfig { TabType = TabType.FolderPortal, FolderPath = destDir };
            var dropped = await svc.DropIntoTabAsync(fTab, null, storageItems);
            Assert(dropped, "FolderPortal drop should succeed");
            Assert(File.Exists(Path.Combine(destDir, "sample.txt")), "sample.txt should exist in destination");
        }
        finally
        {
            if (Directory.Exists(srcDir)) Directory.Delete(srcDir, recursive: true);
            if (Directory.Exists(destDir)) Directory.Delete(destDir, recursive: true);
        }
    }

    private static async Task TestFolderWatcherAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "DeskOrgTest_Watch_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var watcher = new FolderWatcherService(() => tcs.TrySetResult(true));
            watcher.Watch(tempDir);

            File.WriteAllText(Path.Combine(tempDir, "trigger.txt"), "1");
            var completed = await Task.WhenAny(tcs.Task, Task.Delay(3000));
            Assert(completed == tcs.Task && tcs.Task.Result, "FolderWatcherService did not fire within 3s");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static Task TestConfigAndStyleClone()
    {
        var svc = new ConfigService();
        var loaded = svc.Load();
        Assert(loaded.Panels.Count >= 1, "ConfigService.Load should return at least 1 panel");

        var s1 = new PanelStyleConfig
        {
            ShadowColor = "#FF00FF",
            ShadowBlurRadius = 30,
            BackdropMode = BackdropMode.Transparent,
            TitleColor = "#00FFAA",
            TitleAlignment = TitleAlignment.Center,
            IconArrangement = IconArrangementMode.Freeform,
            TabStripColor = "#112233",
            ActiveTabColor = "#445566"
        };
        var s2 = s1.Clone();
        s2.ShadowColor = "#000000";
        Assert(s1.ShadowColor == "#FF00FF", "PanelStyleConfig.Clone should be independent");

        var tmpStyle = Path.Combine(Path.GetTempPath(), $"style_{Guid.NewGuid():N}.json");
        var tmpCfg = Path.Combine(Path.GetTempPath(), $"cfg_{Guid.NewGuid():N}.json");
        try
        {
            ConfigService.ExportPanelStyle(s1, tmpStyle);
            var importedStyle = ConfigService.ImportPanelStyle(tmpStyle);
            Assert(importedStyle is not null && importedStyle.BackdropMode == BackdropMode.Transparent && importedStyle.TitleAlignment == TitleAlignment.Center && importedStyle.IconArrangement == IconArrangementMode.Freeform, "PanelStyle JSON roundtrip failed");

            loaded.Panels[0].Tabs[0].CustomFolderOrders[@"C:\Test"] = [@"C:\Test\b.txt", @"C:\Test\a.txt"];
            loaded.Panels[0].Tabs[0].FreeformPositions[@"C:\Test\a.txt"] = new ItemPosition { X = 123, Y = 45 };
            ConfigService.ExportConfig(loaded, tmpCfg);
            var importedCfg = ConfigService.ImportConfig(tmpCfg);
            Assert(importedCfg is not null && importedCfg.Panels.Count == loaded.Panels.Count && importedCfg.Panels[0].Tabs[0].FreeformPositions[@"C:\Test\a.txt"].X == 123, "AppConfig JSON roundtrip failed");
        }
        finally
        {
            if (File.Exists(tmpStyle)) File.Delete(tmpStyle);
            if (File.Exists(tmpCfg)) File.Delete(tmpCfg);
        }
        return Task.CompletedTask;
    }

    private static Task TestModel3DPreview()
    {
        var tmpObj = Path.Combine(Path.GetTempPath(), $"cube_{Guid.NewGuid():N}.obj");
        var tmpStl = Path.Combine(Path.GetTempPath(), $"tri_{Guid.NewGuid():N}.stl");
        try
        {
            File.WriteAllText(tmpObj, """
                v -1 -1 -1
                v  1 -1 -1
                v  1  1 -1
                v -1  1 -1
                v -1 -1  1
                v  1 -1  1
                v  1  1  1
                v -1  1  1
                f 1 2 3 4
                f 5 6 7 8
                f 1 2 6 5
                f 2 3 7 6
                f 3 4 8 7
                f 4 1 5 8
                """);

            File.WriteAllText(tmpStl, """
                solid tri
                  facet normal 0 0 1
                    outer loop
                      vertex 0 0 0
                      vertex 1 0 0
                      vertex 0 1 0
                    endloop
                  endfacet
                endsolid tri
                """);

            var svc = new Model3DPreviewService();
            var objMesh = svc.LoadMesh(tmpObj);
            Assert(objMesh is not null && objMesh.OriginalTriangleCount == 12, "OBJ cube should have 12 triangulated faces");
            var objPixels = Model3DPreviewService.RenderBgra(objMesh!, 120, 80, 0.6f, 0.4f, 1.0f);
            Assert(objPixels.Where((b, i) => i % 4 == 3 && b > 0).Any(), "OBJ render produced zero opaque pixels");

            var stlMesh = svc.LoadMesh(tmpStl);
            Assert(stlMesh is not null && stlMesh.OriginalTriangleCount == 1, "ASCII STL should have 1 triangle");
            var stlPixels = Model3DPreviewService.RenderBgra(stlMesh!, 120, 80, 0.2f, 0.2f, 1.2f);
            Assert(stlPixels.Where((b, i) => i % 4 == 3 && b > 0).Any(), "STL render produced zero opaque pixels");
        }
        finally
        {
            if (File.Exists(tmpObj)) File.Delete(tmpObj);
            if (File.Exists(tmpStl)) File.Delete(tmpStl);
        }
        return Task.CompletedTask;
    }

    private static Task TestArrangementAndTransparentStress()
    {
        var modes = new[] { BackdropMode.Acrylic, BackdropMode.Transparent, BackdropMode.Mica, BackdropMode.Solid };
        var style = new PanelStyleConfig();
        for (var i = 0; i < 200; i++)
        {
            style.BackdropMode = modes[i % modes.Length];
            style.InfillOpacity = (i % 5) * 0.25;
            style.TitleAlignment = (TitleAlignment)(i % 3);
            style.IconArrangement = (IconArrangementMode)(i % 3);
            var clone = style.Clone();
            Assert(clone.BackdropMode == style.BackdropMode, "BackdropMode mismatch during stress clone");
            Assert(clone.InfillOpacity == style.InfillOpacity, "InfillOpacity mismatch during stress clone");
        }
        return Task.CompletedTask;
    }
}
