using NFADesk.Core;

namespace NFADesk.Tests;

public sealed class SetupInputTests
{
    [Theory]
    [InlineData("4/5/80", "04/05/1980")]
    [InlineData("04-05-1980", "04/05/1980")]
    [InlineData("1980-04-05", "04/05/1980")]
    [InlineData(" 4 / 5 / 26 ", "04/05/2026")]
    [InlineData("4/5/27", "04/05/1927")]
    [InlineData("2024-2-29", "02/29/2024")]
    [InlineData("02/29/2025", "02/29/2025")]
    [InlineData("2/29/25", "2/29/25")]
    [InlineData("13-40-2020", "13-40-2020")]
    [InlineData("not a date", "not a date")]
    [InlineData("", "")]
    public void DateUsesUsOrderAndTheCurrentYearCutoff(string value, string expected) =>
        Assert.Equal(expected, SetupInput.Date(value, currentYear: 2026));

    [Theory]
    [InlineData(" georgia ", "GA", "Georgia")]
    [InlineData("ga", "GA", "Georgia")]
    [InlineData("New York", "NY", "New York")]
    [InlineData("district of columbia", "DC", "District of Columbia")]
    [InlineData("Wyoming", "WY", "Wyoming")]
    [InlineData("unknown", "unknown", "unknown")]
    [InlineData("", "", "")]
    public void StateHasSeparateDisplayAndHelperFormats(string value, string code, string name)
    {
        Assert.Equal(code, SetupInput.State(value));
        Assert.Equal(name, SetupInput.StateName(value));
    }

    [Theory]
    [InlineData(" 0 1234 ", "01234")]
    [InlineData("12345 6789", "12345-6789")]
    [InlineData(" 12345 - 6789 ", "12345-6789")]
    [InlineData("123456789", "12345-6789")]
    [InlineData("12345", "12345")]
    [InlineData("1234", "1234")]
    [InlineData("12A45", "12A45")]
    [InlineData("", "")]
    public void ZipKeepsLeadingZeroAndFormatsZipPlusFour(string value, string expected) =>
        Assert.Equal(expected, SetupInput.Zip(value));
}
