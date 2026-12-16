using ModCommon.Services;
using ModScanSharp.ViewModels;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     `Display Definition` 对话框（Setup ▸ Data Definition，ID 32792；parity §4.2）模型接线：
    ///     初值取自文档定义行、Point Address 永远是裸十进制、OK 写回五项、Seconds 单选折算毫秒。
    /// </summary>
    public class DisplayDefinitionDialogTests
    {
        [Fact]
        public void InitialValues_ComeFromTheDocumentDefinitionRow()
        {
            ModScanViewModel document = new()
            {
                DeviceIdText = "3",
                SelectedPointTypeIndex = 1,
                AddressText = "0005",
                LengthText = "20",
                PollIntervalText = "250",
            };

            DisplayDefinitionDialogViewModel dialog = new(document);

            Assert.Equal("3", dialog.SlaveAddressText);
            Assert.Equal(1, dialog.PointTypeIndex);
            Assert.Equal("5", dialog.PointAddressText);
            Assert.Equal("20", dialog.LengthText);
            Assert.Equal("250", dialog.ScanRateText);
            Assert.True(dialog.MillisecondsSelected);
            Assert.False(dialog.SecondsSelected);
        }

        [Fact]
        public void PointAddress_IsBareDecimal_EvenWhenHexAddressesIsOn()
        {
            ModScanViewModel document = new() { HexAddresses = true, AddressText = "0600" };

            DisplayDefinitionDialogViewModel dialog = new(document);

            Assert.Equal("1536", dialog.PointAddressText);
        }

        [Fact]
        public void Commit_WritesTheFiveFieldsBackToTheDocument()
        {
            ModScanViewModel document = new();
            DisplayDefinitionDialogViewModel dialog = new(document)
            {
                SlaveAddressText = "9",
                PointTypeIndex = 0,
                PointAddressText = "12",
                LengthText = "8",
                ScanRateText = "2",
                SecondsSelected = true,
            };

            dialog.Commit();

            Assert.Equal("9", document.DeviceIdText);
            Assert.Equal(0, document.SelectedPointTypeIndex);
            Assert.Equal("0012", document.AddressText);
            Assert.Equal("8", document.LengthText);
            Assert.Equal("2000", document.PollIntervalText);
        }

        [Fact]
        public void Commit_KeepsTheDocumentAddressHexStyle_WhenHexAddressesIsOn()
        {
            ModScanViewModel document = new() { HexAddresses = true };
            DisplayDefinitionDialogViewModel dialog = new(document)
            {
                PointAddressText = "1536",
            };

            dialog.Commit();

            Assert.Equal("0600", document.AddressText);
        }

        [Fact]
        public void ScanRate_SecondsMultipliesByThousand()
        {
            DisplayDefinitionDialogViewModel dialog = new() { ScanRateText = "5", SecondsSelected = true };
            Assert.Equal(5000, dialog.ResolveScanRateMs());

            dialog.SecondsSelected = false;
            dialog.MillisecondsSelected = true;
            Assert.Equal(5, dialog.ResolveScanRateMs());
        }

        [Fact]
        public void DialogPointTypes_CarryNoColon()
        {
            DisplayDefinitionDialogViewModel dialog = new();

            Assert.Equal(MenuConstants.DialogPointTypes, dialog.PointTypes.ToArray());
            Assert.DoesNotContain(dialog.PointTypes, p => p.Contains(':'));
        }
    }
}
