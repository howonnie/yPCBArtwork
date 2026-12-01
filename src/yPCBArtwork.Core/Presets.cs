// yPCBArtwork - 보드 구성 프리셋 (레이어 + 부품 간격)
//
//  실측(부품 279개 / 넷 235개 2층 보드) 결과를 바탕으로 한 구성:
//   - 완성률을 가장 크게 올리는 것은 부품 간 배선 채널(PlaceSpacing → 보드 크기)
//   - 4층(내층 GND/전원 평면)은 같은 크기에서 완성률 이득은 작지만 평면이 끊기지 않음(노이즈/SI 유리)
using System.Text.RegularExpressions;

namespace YPcb.Core;

public class BoardPreset
{
    public string Name = "";
    public int Layers;
    public double Spacing;
    public bool Fine;      // 미세 규칙: 트랙 10mil(0.254) / 간격 8mil(0.2) / 비아 0.6(드릴 0.3) — 이전 YPC8 아트웍(PADS) 실측값
    public override string ToString() => Name;

    public static readonly BoardPreset[] All =
    {
        new() { Name = "2층 · 미세 10/8mil · 비아 0.6 (이전 YPC8 아트웍 규칙)", Layers = 2, Spacing = 1.0, Fine = true },
        new() { Name = "2층 · 기본 간격 (×1.0)", Layers = 2, Spacing = 1.0 },
        new() { Name = "2층 · 넓게 (×1.5, 보드 약 1.5배)", Layers = 2, Spacing = 1.5 },
        new() { Name = "2층 · 아주 넓게 (×2.0, 보드 약 2배)", Layers = 2, Spacing = 2.0 },
        new() { Name = "4층 내층 평면 · 기본 간격 (×1.0)", Layers = 4, Spacing = 1.0 },
        new() { Name = "4층 내층 평면 · 넓게 (×1.5)", Layers = 4, Spacing = 1.5 },
        new() { Name = "4층 내층 평면 · 아주 넓게 (×2.0)", Layers = 4, Spacing = 2.0 },
    };

    static readonly Regex GroundRx = new(@"GND|^0V$|^VSS|^\d+G$|^G$", RegexOptions.IgnoreCase);
    static readonly Regex PowerRx = new(@"^[+]?\d+([.]\d+)?V\d*$|^\d+V\d+$|^V(CC|DD|BUS|IN|BAT|SYS)|^[A-Z]?\d+V$|^\+\w+", RegexOptions.IgnoreCase);

    public static bool LooksGround(Net n) => GroundRx.IsMatch(n.Name);
    public static bool LooksPower(Board b, Net n) => !LooksGround(n) && (b.IsPowerNet(n) || PowerRx.IsMatch(n.Name));

    /// <summary>평면용 넷 자동 선택: (가장 큰 접지 넷, 가장 큰 전원 넷)</summary>
    public static (Net? ground, Net? power) PickPlaneNets(Board b)
    {
        var gnd = b.Nets.Where(n => LooksGround(n)).OrderByDescending(n => n.Pads.Count).FirstOrDefault();
        var pwr = b.Nets.Where(n => n != gnd && LooksPower(b, n)).OrderByDescending(n => n.Pads.Count).FirstOrDefault();
        return (gnd, pwr);
    }

    /// <summary>규칙에 적용 (배치/배선은 호출 측에서). 적용 내용 설명을 돌려줌</summary>
    public string Apply(Board b)
    {
        var R = b.Rules;
        R.PlaceSpacing = Spacing;
        if (Fine) { R.TrackWidth = 0.254; R.Clearance = 0.2; R.ViaDia = 0.6; R.ViaDrill = 0.3; }
        var (gnd, pwr) = PickPlaneNets(b);
        if (Layers == 4)
        {
            R.Layers = 4;
            var parts = new List<string>();
            if (gnd != null) parts.Add(gnd.Name + ":1");
            if (pwr != null) parts.Add(pwr.Name + ":2");
            R.PourNets = string.Join(",", parts);
            return $"4층: IN1={gnd?.Name ?? "(없음)"}, IN2={pwr?.Name ?? "(없음)"} 평면, 부품 간격 ×{Spacing}";
        }
        R.Layers = 2;
        R.PourNets = gnd != null ? gnd.Name + ":B" : "";
        return $"2층: {(gnd != null ? gnd.Name + " BOTTOM 동박(혼합)" : "동박 없음")}, 부품 간격 ×{Spacing}" + (Fine ? ", 트랙 0.254 / 간격 0.2 / 비아 0.6" : "");
    }
}
