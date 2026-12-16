using ModCommon.Models;
using ModCommon.Services;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Document persistence (user ruling Q4=A: readable JSON, not the reference's
    ///     private binary CArchive). Round-trip must preserve every definition and
    ///     display field; malformed / newer-version files must fail loudly.
    /// </summary>
    public class DocumentFileTests
    {
        private static ScanDocumentState Sample() => new()
        {
            Name = "ModSca2",
            DeviceId = 7,
            Address = 100,
            Length = 40,
            PointType = PointType.InputRegister,
            DisplayFormat = DisplayFormat.Float,
            ByteOrder = ByteOrder.LittleEndian,
            ShowData = false,
            ShowTraffic = true,
            HexAddresses = true,
            ScanRateMs = 250,
            WindowWidth = 800,
            WindowHeight = 300,
        };

        [Fact]
        public void RoundTrip_PreservesEveryField()
        {
            ScanDocumentState original = Sample();

            ScanDocumentState restored = DocumentFile.FromJson(DocumentFile.ToJson(original));

            Assert.Equal(original.Name, restored.Name);
            Assert.Equal(original.DeviceId, restored.DeviceId);
            Assert.Equal(original.Address, restored.Address);
            Assert.Equal(original.Length, restored.Length);
            Assert.Equal(original.PointType, restored.PointType);
            Assert.Equal(original.DisplayFormat, restored.DisplayFormat);
            Assert.Equal(original.ByteOrder, restored.ByteOrder);
            Assert.Equal(original.ShowData, restored.ShowData);
            Assert.Equal(original.ShowTraffic, restored.ShowTraffic);
            Assert.Equal(original.HexAddresses, restored.HexAddresses);
            Assert.Equal(original.ScanRateMs, restored.ScanRateMs);
            Assert.Equal(original.WindowWidth, restored.WindowWidth);
            Assert.Equal(original.WindowHeight, restored.WindowHeight);
        }

        [Fact]
        public void Json_IsReadableAndCarriesVersionAndNames()
        {
            string json = DocumentFile.ToJson(Sample());

            Assert.Contains("\"version\": 1", json);
            Assert.Contains("\"document\"", json);
            // enums are written as names, not numbers, so the file stays readable
            Assert.Contains("\"InputRegister\"", json);
            Assert.Contains("\"Float\"", json);
            Assert.Contains("\"LittleEndian\"", json);
        }

        [Fact]
        public void SaveAndLoad_WriteAtomicallyAndRoundTrip()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-doc-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "ModSca2" + DocumentFile.ScanExtension);
            try
            {
                DocumentFile.Save(path, Sample());

                Assert.True(File.Exists(path));
                Assert.False(File.Exists(path + ".tmp"));   // temp file cleaned up by the move

                ScanDocumentState loaded = DocumentFile.Load(path);
                Assert.Equal("ModSca2", loaded.Name);
                Assert.Equal(40, loaded.Length);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void MalformedJson_ThrowsInvalidData()
        {
            Assert.Throws<InvalidDataException>(() => DocumentFile.FromJson("{ not json"));
        }

        [Fact]
        public void MissingBody_ThrowsInvalidData()
        {
            Assert.Throws<InvalidDataException>(() => DocumentFile.FromJson("{ \"version\": 1 }"));
        }

        [Fact]
        public void NewerVersion_ThrowsInsteadOfGuessing()
        {
            string json = DocumentFile.ToJson(Sample()).Replace("\"version\": 1", "\"version\": 99", StringComparison.Ordinal);
            Assert.Throws<InvalidDataException>(() => DocumentFile.FromJson(json));
        }

        [Fact]
        public void Extensions_AreTheClassicPerAppOnes()
        {
            Assert.Equal(".modscan", DocumentFile.ScanExtension);
            Assert.Equal(".modsim", DocumentFile.SimExtension);
        }
    }
}
