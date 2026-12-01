// yPCBArtwork - 내장 샘플 (555 블링커, samples/blinker.edf 와 동일)
namespace YPcb.Core;

public static class Samples
{
    public static string BlinkerEdf()
    {
        using var s = typeof(Samples).Assembly.GetManifestResourceStream("YPcb.Samples.blinker.edf")
            ?? throw new InvalidOperationException("샘플 리소스 없음");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
