// yPCBArtwork - 도움말: 사용설명서(docs/사용설명서.md 를 실행 파일에 넣어 둠)·단축키 표·변경 내역 창
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    /// <summary>단축키 한 곳 정리 (단축키 표 창과 사용설명서가 같은 내용)</summary>
    public static readonly (string Group, string Key, string What)[] Shortcuts =
    {
        ("파일", "Ctrl+O", "EDF 열기"),
        ("파일", "Ctrl+Shift+O", "프로젝트(.ypcb) 열기"),
        ("파일", "Ctrl+S / Ctrl+Shift+S", "저장 / 다른 이름으로 저장"),
        ("파일", "Ctrl+Z / Ctrl+Y", "되돌리기 / 다시 실행"),
        ("파일", "Ctrl+P", "인쇄"),
        ("파일", "Ctrl+Shift+P", "사진처럼 보기 (공장에서 나온 실물 미리보기, PNG 저장)"),
        ("파일", "Ctrl+Shift+E", "3D 모델 내보내기 (GLB, 부품 실장)"),
        ("작업 순서", "F6", "자동배치"),
        ("작업 순서", "F7", "자동배선 (배선 중에 다시 누르면 중지)"),
        ("작업 순서", "F8", "DRC 검사"),
        ("작업 순서", "F9", "Gerber 출력"),
        ("작업 순서", "F11 / Shift+F11", "배선 다듬기: 고른 구간(안 골랐으면 구역 끌기) / 보드 전체"),
        ("보기", "Home 또는 F", "화면 맞춤 (Fit)"),
        ("보기", "휠 · + / -", "확대 / 축소 (+/- 는 고른 것이 없을 때)"),
        ("보기", "오른쪽·가운데 끌기", "화면 이동"),
        ("보기", "L", "활성 레이어 TOP → BOTTOM → 부품 (Layer)"),
        ("보기", "F2", "고른 부품으로 화면 이동"),
        ("보기", "F4", "오른쪽 패널 숨기기 / 보이기"),
        ("선택", "클릭", "부품 · 핀(패드) · 배선 · 비아 고르기"),
        ("선택", "Shift+클릭", "부품 더하기 / 빼기 (그룹 부품은 그룹째)"),
        ("선택", "Ctrl+클릭", "그룹 안의 부품 하나만"),
        ("선택", "빈 곳 끌기", "상자 안 부품 모두 고르기"),
        ("선택", "Esc", "선택 풀기 · 하던 일 취소"),
        ("선택", "Del", "고른 배선 구간 · 비아 · 글자 · 영역 · 컷아웃 · 슬롯홀 지우기"),
        ("부품", "R", "회전 (우로 90°, 여러 개면 묶음째) — Rotate"),
        ("부품", "B", "TOP ↔ BOTTOM 면 바꾸기 — Bottom"),
        ("부품", "X / Y", "좌우 / 상하 대칭 이동 (2개 이상)"),
        ("부품", "K", "고정 켜기/끄기 (배선을 골랐으면 배선 잠금) — locK"),
        ("부품", "G / Shift+G", "그룹 만들기 / 그룹 풀기 — Group"),
        ("부품", "N", "부품 번호 글자 가로 / 세로 — Number"),
        ("부품", "화살표", "이동 한 칸 (Shift 0.254mm, Ctrl 0.0254mm)"),
        ("부품", "H", "이동 한 칸 바꾸기 1.27 → 0.635 → 0.3175 → 0.254mm"),
        ("배선", "W", "수동배선 모드 켜기/끄기 — Wire"),
        ("배선", "V", "(수동배선 중) 비아 놓고 레이어 바꾸기 — Via"),
        ("배선", "A", "(수동배선 중) 흰 핀까지 자동 연결 — Auto"),
        ("배선", "E", "고른 배선 넓히기: 선분 → 핀 to 핀 → 넷 — Expand"),
        ("배선", "F11", "고른 배선 다듬기 (0/45/90°, 계단·쓸모없는 비아 정리)"),
        ("배선", "Shift+R", "고른 구간 다시 배선 — Reroute"),
        ("배선", "Shift+W / + / -", "고른 배선 두께 창 / 0.05mm 굵게·가늘게"),
        ("배선", "S", "핀 스왑 (마우스 아래 핀) — Swap"),
        ("실크·도구", "T", "실크 글자 넣기 — Text"),
        ("실크·도구", "M", "거리 재기 — Measure"),
        ("실크·도구", "U", "보드 안쪽 컷아웃: 사각형 → 원 → 다각형 → 끝 — cUtout"),
        ("실크·도구", "O", "슬롯홀 그리기 켜기/끄기 — slOt"),
        ("실크·도구", "Enter / Backspace", "(다각형 컷아웃 그리는 중) 닫기 / 마지막 점 빼기"),
        ("도움말", "F1 / Shift+F1", "사용설명서 / 단축키 표"),
    };

    /// <summary>K: 배선을 골랐으면 배선 잠금, 부품이면 고정</summary>
    void LockKey()
    {
        if (view.SelTrack != null) { if (!view.ToggleLockSelected()) stInfo.Text = "K: 먼저 배선이나 부품을 고르세요"; return; }
        if (view.ToggleFixedSelected()) RefreshAll();
        else stInfo.Text = "K: 먼저 부품이나 배선을 고르세요";
    }

    static string Resource(string name)
    {
        try
        {
            using var s = typeof(MainForm).Assembly.GetManifestResourceStream(name);
            if (s == null) return "";
            using var r = new StreamReader(s); return r.ReadToEnd();
        }
        catch { return ""; }
    }

    void ShowManual() => ShowDoc("yPCBArtwork 사용설명서", Resource("YPcb.App.Manual.md"));
    void ShowChangelog() => ShowDoc("yPCBArtwork 변경 내역", Resource("YPcb.App.CHANGELOG.md"));
    void ShowShortcuts()
    {
        var sb = new System.Text.StringBuilder("# 단축키\n\n작업 순서는 **F6 자동배치 → F7 자동배선 → F8 DRC → F9 Gerber**, 다듬기는 **F11** 입니다. 왼쪽 도구 막대 아이콘에 마우스를 올려도 단축키가 보입니다.\n\n");
        foreach (var g in Shortcuts.GroupBy(s => s.Group))
        {
            sb.Append("## ").Append(g.Key).Append("\n\n| 키 | 하는 일 |\n|---|---|\n");
            foreach (var s in g) sb.Append("| ").Append(s.Key).Append(" | ").Append(s.What).Append(" |\n");
            sb.Append('\n');
        }
        ShowDoc("yPCBArtwork 단축키", sb.ToString());
    }

    /// <summary>마크다운 문서를 목차가 있는 도움말 창으로 (같은 제목 창이 열려 있으면 그 창을 앞으로)</summary>
    void ShowDoc(string title, string md)
    {
        if (md.Length == 0) md = "# " + title + "\n\n내용을 찾지 못했습니다. 소스의 docs 폴더를 보세요.";
        foreach (Form f in OwnedForms) if (f is HelpForm h && h.Text == title) { h.Activate(); return; }
        var w = new HelpForm(title, md) { Icon = Icon };
        w.Show(this);
    }
}
