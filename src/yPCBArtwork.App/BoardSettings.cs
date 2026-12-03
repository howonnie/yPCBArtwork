// yPCBArtwork - 설계규칙 편집용 PropertyGrid 래퍼
using System.ComponentModel;
using YPcb.Core;

namespace YPcb.App;

public class BoardSettings
{
    readonly Board b;
    public BoardSettings(Board board) { b = board; }
    Rules R => b.Rules;

    [Category("1. 보드"), DisplayName("폭 (mm)")] public double Width { get => b.Width; set => b.Width = Math.Max(5, value); }
    [Category("1. 보드"), DisplayName("높이 (mm)")] public double Height { get => b.Height; set => b.Height = Math.Max(5, value); }
    [Category("1. 보드"), DisplayName("모서리 둥글게 (반지름 mm)"), Description("보드 네 귀퉁이를 이 반지름으로 둥글게 (0 = 직각). Gerber 외곽(GKO)·화면·인쇄에 반영되고, 자동배치·자동배선·동박 채우기·DRC 가 둥근 외곽을 지킵니다. 보통 1~3mm")]
    public double CornerRadius { get => R.CornerRadius; set => R.CornerRadius = Math.Clamp(value, 0, Math.Min(b.Width, b.Height) / 2); }
    [Category("1. 보드"), DisplayName("레이어 수"), Description("1 = 단면(BOTTOM), 2 = 양면, 4 = 4층 (TOP/BOTTOM 신호 + 내층 IN1/IN2 평면 — '채우기 넷'에 GND:1, 3.3V:2 처럼 지정)")]
    public int Layers { get => R.Layers; set => R.Layers = value <= 1 ? 1 : (value >= 3 ? 4 : 2); }
    [Category("1. 보드"), DisplayName("자동 크기 면적 배율"), Description("자동배치 시 보드 면적 = 부품 면적 × 이 값 (클수록 넓은 보드)")]
    public double PlaceArea { get => R.PlaceArea; set => R.PlaceArea = Math.Clamp(value, 1.0, 10); }
    [Category("1. 보드"), DisplayName("부품 간격 배율"), Description("부품 사이 배선 채널 폭 배율 (클수록 배선 여유)")]
    public double PlaceSpacing { get => R.PlaceSpacing; set => R.PlaceSpacing = Math.Clamp(value, 0.3, 5); }
    [Category("1. 보드"), DisplayName("비슷한 회로 일렬 배치"), Description("자동배치 때 같은 부품·값에 같은 종류의 부품이 붙은 것(LED+저항 채널 등, 3개 이상)을 한 줄로 가지런히 놓음. 끄면 배선 길이만 봄")]
    public bool PlaceRows { get => R.PlaceRows; set => R.PlaceRows = value; }
    [Category("1. 보드"), DisplayName("부품 역할 배치"), Description("커넥터에만 연결된 부품은 그 커넥터 핀 옆, 버퍼·포토커플러(TLP291-4 등) 핀에 붙은 부품은 그 변 바깥에 핀 순서대로 짧은 쪽으로 나란히, 풀업·풀다운은 IC 핀 옆, 바이패스 콘덴서는 IC 전원 핀 옆. CPU 처럼 핀 많은 IC 는 핀이 향한 쪽에 상대 부품이 오도록 방향·위치를 정함")]
    public bool PlaceRoles { get => R.PlaceRoles; set => R.PlaceRoles = value; }
    [Category("1. 보드"), DisplayName("정밀 배치 시간 (초)"), Description("자동배치 후보 하나마다 부품을 무작위로 옮기고 돌리고 맞바꿔 보며 연결 길이와 배선 혼잡을 줄이는 시간. 길수록 좋아지지만 오래 걸림. 0 = 건너뜀 (빠른 배치)")]
    public double PlaceEffort { get => R.PlaceEffort; set => R.PlaceEffort = Math.Clamp(value, 0, 600); }
    [Category("1. 보드"), DisplayName("배치 후보 수"), Description("정밀 배치는 할 때마다 결과가 조금씩 다름. 후보를 이만큼 만들어 각각 빠른 시험 배선을 해 보고, 가장 많이 연결되는 배치를 고름. 1 = 비교 안 함")]
    public int PlaceTrials { get => R.PlaceTrials; set => R.PlaceTrials = Math.Clamp(value, 1, 20); }

    [Category("2. 배선 규칙"), DisplayName("신호 트랙폭")] public double TrackWidth { get => R.TrackWidth; set => R.TrackWidth = Math.Max(0.05, value); }
    [Category("2. 배선 규칙"), DisplayName("전원 트랙폭")] public double PowerWidth { get => R.PowerWidth; set => R.PowerWidth = Math.Max(0.05, value); }
    [Category("2. 배선 규칙"), DisplayName("파인피치 neck 폭"), Description("이웃 패드 간격 0.8mm 미만 부품(QFP/TSSOP 등) 주변 1.2mm 에서 쓰는 좁은 트랙폭")]
    public double NeckWidth { get => R.NeckWidth; set => R.NeckWidth = Math.Max(0.05, value); }
    [Category("2. 배선 규칙"), DisplayName("클리어런스")] public double Clearance { get => R.Clearance; set => R.Clearance = Math.Max(0.05, value); }
    [Category("2. 배선 규칙"), DisplayName("비아 지름")] public double ViaDia { get => R.ViaDia; set => R.ViaDia = Math.Max(0.2, value); }
    [Category("2. 배선 규칙"), DisplayName("비아 드릴")] public double ViaDrill { get => R.ViaDrill; set => R.ViaDrill = Math.Max(0.1, value); }
    [Category("2. 배선 규칙"), DisplayName("외곽 여유")] public double EdgeClear { get => R.EdgeClear; set => R.EdgeClear = Math.Max(0, value); }
    [Category("2. 배선 규칙"), DisplayName("전원 넷"), Description("쉼표로 구분. 전원 트랙폭으로 배선")]
    public string PowerNets { get => R.PowerNets; set => R.PowerNets = value ?? ""; }

    [Category("2b. 동박 채우기"), DisplayName("채우기 넷"), Description("넷:레이어 목록 (T=TOP, B=BOTTOM, 1=IN1, 2=IN2). 예: GND:B / GND:B,3.3V:T / 4층: GND:1,3.3V:2. 비우면 사용 안 함. 내층 평면 넷은 트랙 없이 비아로 연결됩니다")]
    public string PourNets { get => R.PourNets; set => R.PourNets = value ?? ""; }
    [Category("2b. 동박 채우기"), DisplayName("동박 여유 (mm)"), Description("동박과 다른 넷 사이 간격 (클리어런스보다 작으면 클리어런스 사용)")]
    public double PourClearance { get => R.PourClearance; set => R.PourClearance = Math.Max(0.1, value); }
    [Category("2b. 동박 채우기"), DisplayName("평면 레이어 회피 비용"), Description("다른 넷이 동박 레이어를 쓸 때의 추가 비용. 클수록 평면이 덜 쪼개짐 (0 = 사용 안 함)")]
    public double PourBias { get => R.PourBias; set => R.PourBias = Math.Max(0, value); }

    [Category("2b. 동박 채우기"), DisplayName("평면 전용 (트랙 배선 안 함)"), Description("예: 채우기 넷은 트랙 없이 동박으로만 연결 (다른 넷에 공간을 더 줌). 아니오: 트랙으로도 배선한 뒤 남는 공간을 동박으로 채움")]
    public bool PourExclude { get => R.PourExclude; set => R.PourExclude = value; }
    [Category("2b. 동박 채우기"), DisplayName("써멀 릴리프"), Description("예(기본): 채우기 넷의 SMD 패드·스루홀 핀도 다른 넷 패드처럼 둘레를 비우고 상하좌우 십자 스포크 4개로만 연결 (납땜이 쉬움). 다른 넷 동박·외곽에 걸리는 스포크는 뺌. 비아는 통째로 덮음. 아니오: 패드를 동박으로 통째로 덮음")]
    public bool ThermalRelief { get => R.ThermalRelief; set => R.ThermalRelief = value; }
    [Category("2b. 동박 채우기"), DisplayName("써멀 간격 (mm)"), Description("써멀 패드 둘레를 비우는 간격. 0 = 동박 여유와 같게 (클리어런스보다 작으면 클리어런스 사용)")]
    public double ThermalGap { get => R.ThermalGap; set => R.ThermalGap = Math.Max(0, value); }
    [Category("2b. 동박 채우기"), DisplayName("써멀 스포크 폭 (mm)"), Description("십자 연결선 폭. 패드 짧은 변보다 넓으면 패드 크기로 줄임")]
    public double ThermalSpoke { get => R.ThermalSpoke; set => R.ThermalSpoke = Math.Max(0.1, value); }
    [Category("2b. 동박 채우기"), DisplayName("SMD 패드 비아 fanout"), Description("동박이 없는 면의 SMD 패드에 짧은 트랙 + 비아를 만들어 평면에 연결")]
    public bool PourFanout { get => R.PourFanout; set => R.PourFanout = value; }

    [Category("2c. 티어드롭"), DisplayName("티어드롭 길이 배율"), Description("패드 가장자리에서 트랙 쪽으로 넓히는 길이 = 패드 폭 × 이 값 (최대 2mm). 배선 ▾ ▸ 티어드롭 넣기")]
    public double TearLength { get => R.TearLength; set => R.TearLength = Math.Clamp(value, 0.3, 3); }
    [Category("2c. 티어드롭"), DisplayName("티어드롭 폭 배율"), Description("패드 쪽 티어드롭 폭 = 패드 폭 × 이 값 (0.2 ~ 1)")]
    public double TearWidth { get => R.TearWidth; set => R.TearWidth = Math.Clamp(value, 0.2, 1); }

    [Category("2d. 제조 출력"), DisplayName("솔더마스크 여유 (mm)"), Description("솔더마스크(GTS/GBS) 열림을 패드보다 한쪽으로 이만큼 크게. 보통 0.05 ~ 0.1")]
    public double MaskMargin { get => R.MaskMargin; set => R.MaskMargin = Math.Clamp(value, -0.2, 1); }
    [Category("2d. 제조 출력"), DisplayName("솔더 페이스트 여유 (mm)"), Description("메탈 마스크(GTP/GBP) 구멍을 SMD 패드보다 한쪽으로 이만큼 크게 (음수 = 작게, 보통 0 또는 -0.05). 스루홀 패드는 페이스트를 안 냄")]
    public double PasteMargin { get => R.PasteMargin; set => R.PasteMargin = Math.Clamp(value, -0.5, 0.5); }

    [Category("3. 자동배선기"), DisplayName("그리드 (mm)"), Description("0.254mm(10mil) 은 2.54mm 피치 부품과 정렬")]
    public double Grid { get => R.Grid; set => R.Grid = Math.Clamp(value, 0.05, 2); }
    [Category("3. 자동배선기"), DisplayName("비아 비용")] public double ViaCost { get => R.ViaCost; set => R.ViaCost = Math.Max(1, value); }
    [Category("3. 자동배선기"), DisplayName("꺾임 비용")] public double BendCost { get => R.BendCost; set => R.BendCost = Math.Max(0, value); }
    [Category("3. 자동배선기"), DisplayName("Rip-up 한도"), Description("넷 하나가 뜯겨나갈 수 있는 최대 횟수")]
    public int Passes { get => R.Passes; set => R.Passes = Math.Max(0, value); }
    [Category("3. 자동배선기"), DisplayName("반복 횟수"), Description("실패 넷 우선 전체 재배선 반복 수")]
    public int Iterations { get => R.Iterations; set => R.Iterations = Math.Max(1, value); }
}
