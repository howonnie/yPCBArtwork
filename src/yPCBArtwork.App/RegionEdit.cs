// yPCBArtwork - 전원 묶음(배치) 영역 편집: 영역 안 다시 배치, 크기 입력, 지우기
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    ToolStripMenuItem menuRegions = null!, menuRegionAuto = null!;
    static bool regionAutoPlace = true;
    void SetRegionAutoPlace(bool on) { regionAutoPlace = on; menuRegionAuto.Checked = on; UpdateSidePanel(); }

    /// <summary>고친 영역 그대로 모든 묶음을 다시 배치 (영역은 다시 나누지 않음)</summary>
    void RegionsPlaceAll()
    {
        if (board == null || router != null) return;
        if (board.Regions.Count == 0) { stInfo.Text = "전원 묶음 영역이 없습니다. 먼저 전원별 묶어 배치…"; return; }
        Snapshot();
        board.Tracks = board.Tracks.Where(t => t.Locked).ToList();
        board.Vias = board.Vias.Where(v => v.Locked).ToList();
        board.Pours.Clear();
        using var d = new PlaceProgressDialog(board, false, (w, rep, ct) => PowerGroups.PlaceAllRegions(w, rep, ct), "고친 영역대로 전체 다시 배치");
        d.ShowDialog(this);
        if (d.Error != null) { Log("영역대로 다시 배치 오류: " + d.Error.Message); MessageBox.Show(this, "배치 오류: " + d.Error.Message, "고친 영역대로 다시 배치"); return; }
        d.CopyTo(board);
        if (view.Pin1Snap)
        {
            var mem = board.Regions.SelectMany(r => PowerGroups.Members(board, r)).Distinct().Where(i => !board.Components[i].Locked && !board.Components[i].BoardOnly);
            board.AlignToGrid(mem, view.MoveStep, true);
        }
        string fail = d.Result.Failed.Count > 0 ? $" — 못 놓음 {d.Result.Failed.Count}개: " + string.Join(", ", d.Result.Failed.Take(12)) : "";
        Log("고친 영역대로 전체 다시 배치: " + string.Join(" → ", board.Regions.Select(r => $"{r.Name} {r.Refs.Count}개 {r.X2 - r.X1:0.#}×{r.Y2 - r.Y1:0.#}")) + fail);
        stInfo.Text = "고친 영역대로 전체 다시 배치 끝 (잠그지 않은 배선은 지움)" + fail;
        RefreshAll();
    }

    /// <summary>선택한 영역에 묶인 부품만 그 영역 안에 다시 배치</summary>
    void RegionPlaceAgain() => RegionPlaceAgain(true);
    /// <summary>snapshot=false: 크기 조절과 한 번에 되돌리도록 (크기 조절이 이미 스냅샷을 남김)</summary>
    void RegionPlaceAgain(bool snapshot)
    {
        if (board == null || router != null) return;
        if (view.SelectedRegion is not PlaceRegion r || view.SelRegion is not int k) { stInfo.Text = "먼저 영역의 이름표나 테두리를 눌러 고르세요"; return; }
        if (snapshot) Snapshot();
        using var d = new PlaceProgressDialog(board, false, (w, rep, ct) => PowerGroups.PlaceInRegion(w, w.Regions[k], rep, ct), "영역 안 다시 배치: " + r.Name);
        d.ShowDialog(this);
        if (d.Error != null) { if (snapshot && undo.Count > 0) undo.Pop(); MessageBox.Show(this, "배치 오류: " + d.Error.Message, "영역 안 다시 배치"); return; }
        d.CopyTo(board);
        if (view.Pin1Snap)
        {
            var mem = PowerGroups.Members(board, r).Where(i => !board.Components[i].Locked && !board.Components[i].BoardOnly);
            board.AlignToGrid(mem, view.MoveStep, true);
        }
        string fail = d.Result.Failed.Count > 0 ? $" — 영역이 좁아 {d.Result.Failed.Count}개는 영역 밖 빈 곳에 놓음: " + string.Join(", ", d.Result.Failed.Take(12)) : "";
        Log($"영역 안 다시 배치 {r.Name}: 부품 {r.Refs.Count}개, {r.X2 - r.X1:0.##}×{r.Y2 - r.Y1:0.##}mm" + fail);
        stInfo.Text = $"{r.Name} 영역 안 다시 배치 끝" + fail;
        RefreshAll();
    }

    /// <summary>선택한 영역 크기를 숫자로 (왼쪽 위 기준)</summary>
    void RegionSetSize(string w, string h)
    {
        if (board == null || view.SelectedRegion is not PlaceRegion r) return;
        if (!double.TryParse(w, out var ww) || !double.TryParse(h, out var hh) || ww < 2 || hh < 2 || ww > 2000 || hh > 2000)
        { MessageBox.Show(this, "가로·세로는 2 ~ 2000 mm 사이 숫자로 적어 주세요.", "영역 크기"); return; }
        Snapshot();
        r.X2 = Math.Round(r.X1 + ww, 3); r.Y2 = Math.Round(r.Y1 + hh, 3);
        RefreshAll();
        if (regionAutoPlace) RegionPlaceAgain(false);
    }

    void ClearRegions()
    {
        if (board == null || board.Regions.Count == 0) { stInfo.Text = "지울 영역이 없습니다"; return; }
        Snapshot();
        int n = board.Regions.Count;
        board.Regions.Clear(); view.SelRegion = null;
        stInfo.Text = $"전원 묶음 영역 {n}개를 지웠습니다 (부품은 그대로, Ctrl+Z 로 되돌리기)";
        RefreshAll();
    }
}
