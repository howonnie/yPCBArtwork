// yPCBArtwork - 입력 글자 정리
//  한글 입력기(IME)가 전각 모드면 숫자가 '１２．５' 처럼 넓은 유니코드 글자로 들어와 숫자로 읽히지 않는다.
//  전각 ASCII(U+FF01~FF5E)·전각 공백·유니코드 빼기표 등을 보통 ASCII 로 바꾼다.
namespace YPcb.Core;

public static class TextNorm
{
    public static string Ascii(string? s)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch >= '！' && ch <= '～') sb.Append((char)(ch - 0xFEE0));
            else if (ch == '　') sb.Append(' ');
            else if (ch == '−' || ch == '‐' || ch == '‑' || ch == '–') sb.Append('-');
            else if (ch == '。') sb.Append('.');                       // 。
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>전각 글자를 고친 뒤 숫자로 읽기 (점 소수, 실패하면 현재 지역 형식으로도)</summary>
    public static bool TryNum(string? s, out double v)
    {
        var t = Ascii(s).Trim();
        return double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)
            || double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out v);
    }
}
