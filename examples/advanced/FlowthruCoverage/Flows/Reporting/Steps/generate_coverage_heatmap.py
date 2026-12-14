"""Coverage heatmap generation step.

Reads the PivotCoverageRow cells produced by the C# ClassifyCoverage step (one
per entry × library, counted from the canonical fact table) and renders a
static Plotly PNG heatmap:
  - X axis: entries, ordered Library Tests (Core → Extensions → Misc, each
            column under the library it declares as its target, in the Y
            axis's order) | Other Tests | Examples
  - Y axis: libraries, ordered Core → Extensions → Misc and, within each, by
            how many libraries they depend on (most first), then by name; read
            top to bottom, so the diagonal runs from the top left
  - Colour: share of the library's coverable lines the entry ran

A blank (white) cell is an entry that ran none of the library's lines. Grey is
"not measured": a library no report instrumented, or an entry that measured
nothing (its target has no code); the hover says which. The title carries the
run banner and any warnings.
"""

import logging

import pandas as pd
import plotly.graph_objects as go
import plotly.io as pio
from flowthru import step

logger = logging.getLogger(__name__)

_SUBGROUP_ORDER = {"Core": 0, "Extensions": 1, "Misc": 2}


def _clip(text: str, n: int = 150) -> str:
    return text if len(text) <= n else text[: n - 1] + "…"


def banner_annotation(banner: dict, left_margin: int, color: str = "#333333", warn: str = "#B00020") -> dict:
    """The run banner and its warnings (red) as an annotation at the canvas's top left.

    Kept out of the title: kaleido derives a scratch file name from the title.
    Warnings are clipped; the report header has them in full.
    """
    lines = [_clip(line) for line in banner.get("Lines", [])]
    lines += [f"<span style='color:{warn}'>{_clip(w)}</span>" for w in banner.get("Warnings", [])]
    return dict(
        text="<br>".join(lines),
        xref="paper", yref="paper", x=0.0, y=1.14, xshift=-(left_margin - 20),
        xanchor="left", yanchor="bottom",
        align="left", showarrow=False, font=dict(size=12, color=color),
    )


def banner_height(banner: dict) -> int:
    """Pixels the banner annotation needs."""
    return 18 * (len(banner.get("Lines", [])) + len(banner.get("Warnings", [])))


@step(inputs=["PivotCoverageRow", "ReportBanner"], outputs="CoverageHeatmap", cacheable=True)
def generate_coverage_heatmap(pivot_coverage: pd.DataFrame, banner: dict) -> bytes:
    """Static PNG heatmap of the share of each library's lines each entry ran.

    Column (X axis) order is pre-sorted by C# ClassifyCoverageStep.
    Row (Y axis) order is sorted by SrcSubgroup (manifest-authoritative), then
    SrcDependencyCount descending, then name; the first row is drawn at the top.

    Args:
        pivot_coverage: Rows with columns Section, Subgroup, SrcSubgroup, SrcDependencyCount, TestProject,
                        Library, CoveredLines, TotalLines, CoveragePercent, IsGhost,
                        GhostReason, produced by ClassifyCoverageStep.
        banner: The run's ReportBanner (Lines, Warnings).

    Returns:
        PNG image as bytes.
    """
    logger.info(
        f"[generate_coverage_heatmap] {len(pivot_coverage)} rows, "
        f"{pivot_coverage['TestProject'].nunique()} entries, "
        f"{pivot_coverage['Library'].nunique()} libraries"
    )

    real = pivot_coverage[~pivot_coverage["IsGhost"]]
    ghosts = pivot_coverage[pivot_coverage["IsGhost"]]

    # X axis: column order comes directly from the C# sort.
    ordered_columns = list(dict.fromkeys(pivot_coverage["TestProject"]))
    section_of = dict(zip(pivot_coverage["TestProject"], pivot_coverage["Section"]))
    subgroup_of = dict(zip(pivot_coverage["TestProject"], pivot_coverage["Subgroup"]))

    src_subgroup_of = dict(zip(pivot_coverage["Library"], pivot_coverage["SrcSubgroup"]))
    src_dependencies_of = dict(zip(pivot_coverage["Library"], pivot_coverage["SrcDependencyCount"]))
    ordered_rows = sorted(
        pivot_coverage["Library"].unique(),
        key=lambda p: (_SUBGROUP_ORDER.get(src_subgroup_of.get(p, ""), 9), -int(src_dependencies_of.get(p, 0)), p),
    )

    # Ghost rows/columns: present only as ghost anchors, with the reason.
    real_src_set = set(real["Library"].unique())
    real_test_set = set(real["TestProject"].unique())
    ghost_rows = {
        r.Library: r.GhostReason for r in ghosts.itertuples() if r.Library not in real_src_set
        and r.GhostReason.startswith("not measured")
    }
    ghost_cols = {
        r.TestProject: r.GhostReason for r in ghosts.itertuples() if r.TestProject not in real_test_set
    }

    pivot = (
        real.pivot_table(index="Library", columns="TestProject", values="CoveragePercent", aggfunc="max")
        .reindex(index=ordered_rows, columns=ordered_columns)
        .fillna(0.0)
    )
    counts = {(r.Library, r.TestProject): (r.CoveredLines, r.TotalLines) for r in real.itertuples()}

    for src in ghost_rows:
        pivot.loc[src] = -1.0
    for test in ghost_cols:
        pivot[test] = -1.0

    hover = []
    for lib in pivot.index:
        row_hover = []
        for entry in pivot.columns:
            if lib in ghost_rows:
                row_hover.append(f"<b>{lib}</b><br><i>{ghost_rows[lib]}</i>")
            elif entry in ghost_cols:
                row_hover.append(f"<b>{entry}</b><br><i>{ghost_cols[entry]}</i>")
            elif (lib, entry) in counts:
                covered, total = counts[(lib, entry)]
                row_hover.append(
                    f"<b>{lib}</b><br>Entry: {entry}<br>"
                    f"{pivot.loc[lib, entry]:.1f}% ({covered:,} / {total:,} lines)"
                )
            else:
                row_hover.append(f"<b>{lib}</b><br>Entry: {entry}<br>ran none of its lines")
        hover.append(row_hover)

    # Colorscale: -1 = gray (not measured), 0 = white (ran none), 0–100 = plasma→green
    # With zmin=-1 and zmax=100 the normalized position of value v is (v+1)/101.
    _t = lambda v: (v + 1) / 101
    fig = go.Figure(
        data=go.Heatmap(
            z=pivot.values.tolist(),
            x=list(pivot.columns),
            y=list(pivot.index),
            text=hover,
            hovertemplate="%{text}<extra></extra>",
            colorscale=[
                # Ghost rows/columns at -1: Gray
                [0.0, "#BBBBBB"],
                [_t(0) - 1e-4, "#BBBBBB"],
                # Real data around 0% coverage: White
                [_t(0), "#F8F8F8"],
                [_t(0) + 1e-4, "#F8F8F8"],
                # Gradient 1: Plasma
                [_t(0) + 2 * (1e-4), "#0D0887"],
                [_t(20) - 1e-4, "#0D0887"],
                [_t(20) + 1e-4, "#B93289"],
                [_t(40) - 1e-4, "#B93289"],
                [_t(40) + 1e-4, "#F48849"],
                [_t(60) - 1e-4, "#F48849"],
                [_t(60) + 1e-4, "#F0F921"],
                [_t(80) - 1e-4, "#F0F921"],
                # Gradient 2: Green
                [_t(80), "#00DD00"],
                [_t(100), "#00FF00"],
            ],
            zmin=-1,
            zmax=100,
            colorbar=dict(
                title="Lines run %", ticksuffix="%", tickvals=[0, 20, 40, 60, 80, 100]
            ),
        )
    )

    n_cols = len(pivot.columns)
    n_rows = len(pivot.index)
    cell_px = 55
    # Room above the plot for the section labels (paper y 1.05–1.10), the banner and the title.
    margin = dict(l=340, r=140, t=int(n_rows * cell_px * 0.14) + banner_height(banner) + 70, b=280)
    width = max(n_cols * cell_px + margin["l"] + margin["r"], 1500)
    height = n_rows * cell_px + margin["t"] + margin["b"]

    shapes = []
    annotations = [banner_annotation(banner, margin["l"])]

    # ── X axis: section dividers + section labels + subgroup dividers + labels ──

    current_section = None
    section_start = 0
    current_subgroup = None
    subgroup_start = 0

    def _flush_section(section, start, end):
        mid = (start + end - 1) / 2
        annotations.append(
            dict(
                x=mid,
                y=1.10,
                xref="x",
                yref="paper",
                text=f"<b>{section}</b>",
                showarrow=False,
                font=dict(size=13),
                xanchor="center",
            )
        )
        if start > 0:
            shapes.append(
                dict(
                    type="line",
                    x0=start - 0.5,
                    x1=start - 0.5,
                    y0=-0.5,
                    y1=n_rows - 0.5,
                    xref="x",
                    yref="y",
                    line=dict(color="#222222", width=2.5),
                )
            )

    def _flush_subgroup(subgroup, start, end):
        mid = (start + end - 1) / 2
        annotations.append(
            dict(
                x=mid,
                y=1.05,
                xref="x",
                yref="paper",
                text=f"<i>{subgroup}</i>",
                showarrow=False,
                font=dict(size=11, color="#555555"),
                xanchor="center",
            )
        )
        if start > 0 and start != subgroup_boundaries_set.get("section_start"):
            shapes.append(
                dict(
                    type="line",
                    x0=start - 0.5,
                    x1=start - 0.5,
                    y0=-0.5,
                    y1=n_rows - 0.5,
                    xref="x",
                    yref="y",
                    line=dict(color="#999999", width=1, dash="dot"),
                )
            )

    subgroup_boundaries_set = {}

    for i, col in enumerate(pivot.columns):
        sec = section_of.get(col, "Examples")
        sub = subgroup_of.get(col, "") if sec == "Library Tests" else ""

        if sec != current_section:
            if current_section is not None:
                _flush_section(current_section, section_start, i)
                if current_subgroup is not None:
                    _flush_subgroup(current_subgroup, subgroup_start, i)
            current_section = sec
            section_start = i
            subgroup_boundaries_set["section_start"] = i
            current_subgroup = sub
            subgroup_start = i
        elif sub != current_subgroup and sec == "Library Tests":
            _flush_subgroup(current_subgroup, subgroup_start, i)
            current_subgroup = sub
            subgroup_start = i

    if current_section is not None:
        _flush_section(current_section, section_start, n_cols)
        if current_subgroup is not None and current_section == "Library Tests":
            _flush_subgroup(current_subgroup, subgroup_start, n_cols)

    # ── Y axis: subgroup dividers ──────────────────────────────────────────────

    current_y_subgroup = None

    for j, pkg in enumerate(pivot.index):
        sg = src_subgroup_of.get(pkg, "")
        if sg != current_y_subgroup:
            if current_y_subgroup is not None:
                shapes.append(
                    dict(
                        type="line",
                        x0=-0.5,
                        x1=n_cols - 0.5,
                        y0=j - 0.5,
                        y1=j - 0.5,
                        xref="x",
                        yref="y",
                        line=dict(color="#999999", width=1, dash="dot"),
                    )
                )
            current_y_subgroup = sg

    fig.update_layout(
        title=dict(text="Flowthru Coverage Heatmap", font=dict(size=20), y=0.995, yanchor="top"),
        xaxis=dict(title="Test project / example", tickangle=-60, automargin=False),
        yaxis=dict(title="Library", automargin=False, dtick=1, autorange="reversed"),
        shapes=shapes,
        annotations=annotations,
        margin=margin,
        height=height,
        width=width,
    )

    return pio.to_image(fig, format="png", scale=2)
