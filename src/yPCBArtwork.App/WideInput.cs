// yPCBArtwork - 설계규칙 표(PropertyGrid) 등에서 전각 숫자('１２．５')도 받아들이기
//  double/int/string 형식 변환기를 앱 전체에 등록해, 값을 읽기 전에 전각 글자를 ASCII 로 바꾼다.
using System.ComponentModel;
using System.Globalization;
using YPcb.Core;

namespace YPcb.App;

static class WideInput
{
    public static void Register()
    {
        TypeDescriptor.AddAttributes(typeof(double), new TypeConverterAttribute(typeof(WideDoubleConverter)));
        TypeDescriptor.AddAttributes(typeof(int), new TypeConverterAttribute(typeof(WideInt32Converter)));
        TypeDescriptor.AddAttributes(typeof(string), new TypeConverterAttribute(typeof(WideStringConverter)));
    }

    static object? Norm(object? v) => v is string s ? TextNorm.Ascii(s).Trim() : v;
}

public class WideDoubleConverter : DoubleConverter
{
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
    {
        if (value is string s)
        {
            var t = TextNorm.Ascii(s).Trim();
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
            return base.ConvertFrom(context, culture, t);
        }
        return base.ConvertFrom(context, culture, value);
    }
}

public class WideInt32Converter : Int32Converter
{
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
    {
        if (value is string s)
        {
            var t = TextNorm.Ascii(s).Trim();
            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
            // '2.0' 처럼 소수점으로 써도 정수면 받음
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && Math.Abs(d - Math.Round(d)) < 1e-9) return (int)Math.Round(d);
            return base.ConvertFrom(context, culture, t);
        }
        return base.ConvertFrom(context, culture, value);
    }
}

public class WideStringConverter : StringConverter
{
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
        => value is string s ? TextNorm.Ascii(s) : base.ConvertFrom(context, culture, value);
}
