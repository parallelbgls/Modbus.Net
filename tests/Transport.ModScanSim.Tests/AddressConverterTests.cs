using ModCommon.Models;
using ModCommon.Services;

namespace Transport.ModScanSim.Tests
{
    public class AddressConverterTests
    {
        [Theory]
        [InlineData(0, AddressBase.ZeroBased, 0)]
        [InlineData(1, AddressBase.OneBased, 0)]
        [InlineData(40001, AddressBase.OneBased, 40000)]
        [InlineData(100, AddressBase.ZeroBased, 100)]
        public void ToProtocolAddress_AppliesBase(int entered, AddressBase basis, int expected)
        {
            Assert.Equal(expected, AddressConverter.ToProtocolAddress(entered, basis));
        }

        [Theory]
        [InlineData(0, AddressBase.ZeroBased, 0)]
        [InlineData(0, AddressBase.OneBased, 1)]
        [InlineData(40000, AddressBase.OneBased, 40001)]
        public void ToDisplayAddress_AppliesBase(int protocol, AddressBase basis, int expected)
        {
            Assert.Equal(expected, AddressConverter.ToDisplayAddress(protocol, basis));
        }

        [Fact]
        public void RoundTrip_ZeroAndOneBased()
        {
            foreach (AddressBase basis in new[] { AddressBase.ZeroBased, AddressBase.OneBased })
            {
                for (int protocol = 0; protocol < 10; protocol++)
                {
                    int displayed = AddressConverter.ToDisplayAddress(protocol, basis);
                    Assert.Equal(protocol, AddressConverter.ToProtocolAddress(displayed, basis));
                }
            }
        }

        [Theory]
        [InlineData("0001", AddressBase.ZeroBased, 1)]
        [InlineData("0001", AddressBase.OneBased, 0)]
        [InlineData("0x10", AddressBase.ZeroBased, 16)]
        [InlineData("0X10", AddressBase.OneBased, 15)]
        public void TryParse_ClassicFormats(string text, AddressBase basis, int expected)
        {
            Assert.True(AddressConverter.TryParse(text, basis, out int protocol));
            Assert.Equal(expected, protocol);
        }

        [Theory]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("-1")]
        [InlineData("70000")]
        public void TryParse_RejectsInvalid(string text)
        {
            Assert.False(AddressConverter.TryParse(text, AddressBase.ZeroBased, out _));
        }

        [Theory]
        [InlineData("0258", AddressBase.OneBased, 599)]
        [InlineData("0600", AddressBase.OneBased, 1535)]
        [InlineData("0258", AddressBase.ZeroBased, 600)]
        public void TryParseHexDigits_ReadsDigitsAsHexKeepingTheBase(string text, AddressBase basis, int expected)
        {
            // Measured on the reference: with Hex Addresses on, "0258" polls wire 599 and
            // "0600" polls wire 1535 (docs/modscansim-parity.md §7.1).
            Assert.True(AddressConverter.TryParse(text, basis, true, out int protocol));
            Assert.Equal(expected, protocol);
        }

        [Fact]
        public void TryParseHexDigits_RejectsNonHexAndKeepsDecimalModeUnchanged()
        {
            Assert.False(AddressConverter.TryParse("0x12", AddressBase.OneBased, true, out _));
            Assert.False(AddressConverter.TryParse("12Z", AddressBase.OneBased, true, out _));

            // Decimal mode still reads "12" as twelve.
            Assert.True(AddressConverter.TryParse("12", AddressBase.OneBased, false, out int protocol));
            Assert.Equal(11, protocol);
        }
    }
}
