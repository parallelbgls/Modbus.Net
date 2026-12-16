using Avalonia.Media;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     View ▸ Config（Colors ×3：Background / Foreground / Status + Font）的 P6a 锁：
    ///     默认值取参考件实测（
    ///     Background #C0C0C0 / Foreground #000000 / Status #FF0000、Font Courier 10 pt ≈ 13.333 DIP），可改、走 settings.json 持久化并生效到文档 VM。
    /// </summary>
    public class ModScanViewConfigTests
    {
        [Fact]
        public void DisplayAppearance_Defaults_MatchTheReferenceColorsAndFont()
        {
            DisplayAppearance appearance = new();

            Assert.Equal("#C0C0C0", appearance.BackgroundColor);
            Assert.Equal("#000000", appearance.ForegroundColor);
            Assert.Equal("#FF0000", appearance.StatusColor);
            Assert.Equal("Courier New", appearance.FontFamily);
            Assert.Equal(13.333, appearance.FontSize); // Courier 10 pt ≈ 13.333 DIP
        }

        [Fact]
        public void ColorHex_NormalizesAndRejectsGarbage()
        {
            Assert.True(ColorHex.TryNormalize("#1a2b3c", out string normalized));
            Assert.Equal("#1A2B3C", normalized);
            Assert.True(ColorHex.TryNormalize("aabbcc", out normalized));
            Assert.Equal("#AABBCC", normalized);
            Assert.False(ColorHex.TryNormalize("not-a-color", out _));
            Assert.False(ColorHex.TryNormalize("", out _));
        }

        [Fact]
        public void AppSettingsStore_RoundTripsAppearance()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-config-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "settings.json");
                ModScanAppSettings settings = new()
                {
                    Appearance = new DisplayAppearance
                    {
                        BackgroundColor = "#102030",
                        ForegroundColor = "#FFFFFF",
                        StatusColor = "#00FF00",
                        FontFamily = "Courier New",
                        FontSize = 18,
                    },
                };

                AppSettingsStore.Save(path, settings);
                ModScanAppSettings loaded = AppSettingsStore.Load(path);

                Assert.Equal("#102030", loaded.Appearance.BackgroundColor);
                Assert.Equal("#FFFFFF", loaded.Appearance.ForegroundColor);
                Assert.Equal("#00FF00", loaded.Appearance.StatusColor);
                Assert.Equal("Courier New", loaded.Appearance.FontFamily);
                Assert.Equal(18, loaded.Appearance.FontSize);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void AppSettingsStore_MissingAppearance_UsesTheReferenceDefaults()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-config-old-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "settings.json");
                File.WriteAllText(path, "{\"version\":1,\"settings\":{\"autoStartEnabled\":true}}");

                ModScanAppSettings loaded = AppSettingsStore.Load(path);

                Assert.Equal("#C0C0C0", loaded.Appearance.BackgroundColor);
                Assert.Equal("#000000", loaded.Appearance.ForegroundColor);
                Assert.Equal("#FF0000", loaded.Appearance.StatusColor);
                Assert.Equal("Courier New", loaded.Appearance.FontFamily);
                Assert.Equal(13.333, loaded.Appearance.FontSize); // 同上：旧文件无 appearance 时取参考件默认
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        /// <summary>
        ///     旧 settings.json 里已经写明的用户值必须保留（即使恰好等于旧的默认值），只有缺省字段才用新默认。
        /// </summary>
        [Fact]
        public void AppSettingsStore_ExistingAppearanceValues_ArePreserved_NotReplacedByNewDefaults()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-config-legacy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "settings.json");
                File.WriteAllText(path,
                    "{\"version\":1,\"settings\":{\"appearance\":{\"backgroundColor\":\"#C0C0C0\",\"foregroundColor\":\"#000000\","
                    + "\"statusColor\":\"#000000\",\"fontFamily\":\"Consolas\",\"fontSize\":14}}}");

                ModScanAppSettings loaded = AppSettingsStore.Load(path);

                Assert.Equal("#C0C0C0", loaded.Appearance.BackgroundColor);
                Assert.Equal("#000000", loaded.Appearance.ForegroundColor);
                Assert.Equal("#000000", loaded.Appearance.StatusColor);
                Assert.Equal("Consolas", loaded.Appearance.FontFamily);
                Assert.Equal(14, loaded.Appearance.FontSize);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void Shell_Appearance_ChangesEveryDocument_BuildsBrushes_AndPersists()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-config-shell-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string settingsPath = Path.Combine(dir, "settings.json");
                string recentPath = Path.Combine(dir, "recent.json");
                ModScanShellViewModel shell = new(recentPath, settingsPath);
                shell.NewDocumentCommand.Execute(null);

                shell.SetBackgroundColor("#102030");
                shell.SetForegroundColor("#FFFFFF");
                shell.SetStatusColor("#00FF00");
                shell.SetFont("Courier New", 18);

                foreach (ModScanViewModel document in shell.Documents)
                {
                    Assert.Equal("#102030", document.BackgroundColor);
                    Assert.Equal("#FFFFFF", document.ForegroundColor);
                    Assert.Equal("#00FF00", document.StatusColor);
                    Assert.Equal("Courier New", document.FontFamilyName);
                    Assert.Equal(18, document.FontSize);
                    Assert.Equal(Color.Parse("#102030"), Assert.IsType<SolidColorBrush>(document.BackgroundBrush).Color);
                    Assert.Equal(Color.Parse("#FFFFFF"), Assert.IsType<SolidColorBrush>(document.ForegroundBrush).Color);
                    Assert.Equal(Color.Parse("#00FF00"), Assert.IsType<SolidColorBrush>(document.StatusBrush).Color);
                }

                ModScanShellViewModel reloaded = new(recentPath, settingsPath);
                Assert.Equal("#102030", reloaded.Appearance.BackgroundColor);
                Assert.Equal("#FFFFFF", reloaded.Appearance.ForegroundColor);
                Assert.Equal("#00FF00", reloaded.Appearance.StatusColor);
                Assert.Equal("Courier New", reloaded.Appearance.FontFamily);
                Assert.Equal(18, reloaded.Appearance.FontSize);

                ModScanViewModel restored = reloaded.ActiveDocument!;
                Assert.Equal("#102030", restored.BackgroundColor);
                Assert.Equal("#FFFFFF", restored.ForegroundColor);
                Assert.Equal("#00FF00", restored.StatusColor);
                Assert.Equal("Courier New", restored.FontFamilyName);
                Assert.Equal(18, restored.FontSize);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
