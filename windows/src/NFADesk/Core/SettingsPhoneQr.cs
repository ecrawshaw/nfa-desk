using CommunityToolkit.Mvvm.ComponentModel;

namespace NFADesk.Core;

public sealed partial class PhoneServer
{
    private const string QrPrefix = "  qr: ";
    [ObservableProperty] private PhoneQr? qr;
}

public sealed class PhoneQr
{
    private readonly string[] rows;
    private PhoneQr(string[] rows) => this.rows = rows;

    public int Size => rows.Length;
    public bool IsDark(int x, int y) => rows[y][x] == '1';

    public static PhoneQr? Parse(string matrix)
    {
        // QR versions 1 to 40 have 21 to 177 modules, in steps of four.
        if (matrix.Length is < 461 or > 31505) return null;
        var rows = matrix.Split('/');
        var size = rows.Length;
        if (size is < 21 or > 177 || (size - 21) % 4 != 0 ||
            rows.Any(row => row.Length != size || row.Any(pixel => pixel is not ('0' or '1')))) return null;
        return new PhoneQr(rows);
    }
}
