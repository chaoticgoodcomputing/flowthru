"""Per-library provenance coverage icicle chart generation step.

Reads the flat ProvenanceIcicleNode rows produced by BuildProvenanceIcicleStep,
splits them by src library, and renders one Plotly icicle SVG per project — each
tile coloured by an RGB encoding that surfaces unit, integration, and combined
coverage simultaneously.

Hierarchy mirrors the icicle node levels: Project (root) → Directory(/sub-dirs) →
File → Method. Each cell shows the node label and its combined (C), unit (U)
and integration (I) percentages; the hover adds peer coverage, branches and
hits. Tile area is the node's Size: coverable lines, or source lines for a file
no report measured. Excluded files and files with nothing to cover have no
area; the report's appendix lists them.

Colour encoding (per measured tile, ratios in [0,1] of TotalLines):

    R = 1 − ease(IntegrationCovered / TotalLines)
    G =     ease(CombinedCovered    / TotalLines)
    B = 1 − ease(UnitCovered        / TotalLines)

A tile that is not measured is grey and says so; it is never magenta (0%).
When the library's unit or integration coverage was not measured, that
channel reads as 0 and its percentage prints as "—".

``ease`` is piecewise-linear: the first 80% of coverage compresses into the
first 50% of the channel range, and the last 20% expands into the last 50%.
This keeps the saturated green corner reserved for coverage ≥ 80% on all axes,
so partial coverage reads as visibly under-target rather than trending green.

Corner colours fall out as:

    green   (0, 1, 0)  — covered by BOTH unit and integration  (robust)
    yellow  (1, 1, 0)  — unit-only                              (no integration hits it)
    cyan    (0, 1, 1)  — integration-only                       (no unit hits it)
    white   (1, 1, 1)  — peer-only                              (any hits, but not unit or integration)
    magenta (1, 0, 1)  — uncovered                              (no hits at all)

A dark plot background plus thin tile borders keep the white "peer-only" case
distinguishable from the canvas.

SVG is chosen over PNG so reviewers can zoom into method-level slices that would
otherwise be unreadable at any reasonable raster resolution.

Plotly icicle docs: https://plotly.com/python/icicle-charts/
"""

import base64
import io
import logging

import numpy as np
import pandas as pd
import plotly.graph_objects as go
import plotly.io as pio
from PIL import Image, ImageDraw, ImageFont
from flowthru import step

logger = logging.getLogger(__name__)


_LEGEND_URI: str | None = None


def _ease(x):
    """ Quadratic easing for 0.0..0.1

    Reserves the saturated green corner for coverage ≥ 80% on all axes —
    below that, channels stay closer to their uncovered extreme so partial
    coverage doesn't visually approximate the "robust" target state.

    Accepts scalars or numpy arrays.
    """
    return np.round(np.pow(x, 1.3) * 5.0) / 5.0


def _load_font(size: int) -> ImageFont.ImageFont:
    """Best-effort sans-serif font lookup, with Pillow's bundled fallback."""
    for path in (
        "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
        "/usr/share/fonts/dejavu/DejaVuSans-Bold.ttf",
    ):
        try:
            return ImageFont.truetype(path, size)
        except OSError:
            continue
    return ImageFont.load_default(size=size)


def _build_legend_image() -> Image.Image:
    """Build the complete coverage-provenance legend as a single PIL image.

    Bakes backdrop + spectrum + axis labels into one PNG so the spectrum
    renders at full brightness — there's no Plotly shape rendering on top
    of the image and washing the colours out.

    The encoding projects the three-channel provenance space onto a 2D plane
    where the X axis is Integration% (0 at left → 100 at right) and the Y axis
    is Unit% (0 at bottom → 100 at top), using ``G ≅ 1 − min(R, B)``
    (equivalently ``Combined% ≅ max(Unit%, Integration%)``). The approximation
    collapses rare peer-only coverage (true white) into the magenta corner
    so the four "normal" corners stay honest with origin at no-coverage:

        bottom-left  (Int=0, Unit=0)    → magenta  uncovered
        bottom-right (Int=100, Unit=0)  → cyan     integration only
        top-left     (Int=0, Unit=100)  → yellow   unit only
        top-right    (Int=100, Unit=100)→ green    unit + integration  (robust)
    """
    # High-res so the baked image stays crisp when scaled to the chart canvas.
    W, H = 560, 560
    PAD = 28
    img = Image.new("RGB", (W, H), (26, 26, 26))
    draw = ImageDraw.Draw(img)

    title_font = _load_font(28)
    label_font = _load_font(22)
    tick_font = _load_font(18)

    draw.text(
        (W // 2, PAD + 6),
        "Coverage provenance",
        fill=(224, 224, 224),
        font=title_font,
        anchor="mm",
    )

    # Square spectrum centred horizontally, with padding for axes.
    spec_size = 380
    spec_x0 = (W - spec_size) // 2 + 30
    spec_y0 = 90
    spec_x1 = spec_x0 + spec_size
    spec_y1 = spec_y0 + spec_size

    n = 256
    # Origin at bottom-left = (Integration=0, Unit=0) = no coverage = magenta.
    # X: Integration% increases left → right. Y (PIL row 0 = top): Unit%
    # decreases top → bottom. Apply the same easing as the per-tile encoding
    # so the legend's green corner aligns with the ≥80% threshold.
    int_pct = np.tile(np.linspace(0.0, 1.0, n), (n, 1))
    unit_pct = np.tile(np.linspace(1.0, 0.0, n).reshape(-1, 1), (1, n))
    r = 1.0 - _ease(int_pct)
    b = 1.0 - _ease(unit_pct)
    g = 1.0 - np.minimum(r, b)
    rgb = (np.stack([r, g, b], axis=-1) * 255.0).astype(np.uint8)
    spec = Image.fromarray(rgb, mode="RGB").resize(
        (spec_size, spec_size), Image.Resampling.BILINEAR
    )
    img.paste(spec, (spec_x0, spec_y0))
    draw.rectangle([spec_x0, spec_y0, spec_x1, spec_y1], outline=(96, 96, 96), width=1)

    # Y axis: vertical "Unit %" label.
    y_label_img = Image.new("RGBA", (280, 32), (0, 0, 0, 0))
    ImageDraw.Draw(y_label_img).text(
        (140, 16),
        "Unit %",
        fill=(200, 200, 200),
        font=label_font,
        anchor="mm",
    )
    y_label_img = y_label_img.rotate(90, expand=True)
    img.paste(
        y_label_img,
        (spec_x0 - 70, (spec_y0 + spec_y1) // 2 - y_label_img.height // 2),
        y_label_img,
    )
    # Y ticks: 100 at top, 0 at bottom (origin convention).
    draw.text((spec_x0 - 8, spec_y0), "100", fill=(170, 170, 170), font=tick_font, anchor="rt")
    draw.text((spec_x0 - 8, spec_y1), "0", fill=(170, 170, 170), font=tick_font, anchor="rb")

    # X axis: horizontal "Integration %" label.
    draw.text(
        ((spec_x0 + spec_x1) // 2, spec_y1 + 56),
        "Integration %",
        fill=(200, 200, 200),
        font=label_font,
        anchor="mm",
    )
    # X ticks: 0 at left, 100 at right (origin convention).
    draw.text((spec_x0, spec_y1 + 8), "0", fill=(170, 170, 170), font=tick_font, anchor="lt")
    draw.text((spec_x1, spec_y1 + 8), "100", fill=(170, 170, 170), font=tick_font, anchor="rt")

    # Outer border.
    draw.rectangle([0, 0, W - 1, H - 1], outline=(64, 64, 64), width=1)

    return img


def _legend_uri() -> str:
    global _LEGEND_URI
    if _LEGEND_URI is not None:
        return _LEGEND_URI
    buf = io.BytesIO()
    _build_legend_image().save(buf, format="PNG")
    _LEGEND_URI = (
        "data:image/png;base64," + base64.b64encode(buf.getvalue()).decode("ascii")
    )
    return _LEGEND_URI


def _add_legend(fig: go.Figure) -> None:
    """Overlay the prebuilt 2D coverage-provenance legend in the bottom-left.

    Sized to roughly the width of the icicle's project-root column so it
    doesn't clip into the directory-level tiles. The image is square in
    pixels; sizex/sizey scale chosen so the spectrum stays square once
    Plotly stretches it into paper-coords (chart is 3840×2050 effective).
    """
    fig.add_layout_image(
        dict(
            source=_legend_uri(),
            xref="paper", yref="paper",
            x=0.002, y=0.002,
            sizex=0.075,
            sizey=0.139,
            xanchor="left", yanchor="bottom",
            sizing="stretch",
            layer="above",
        )
    )


_UNMEASURED = "#5A5A5A"


def _provenance_colors(sub: pd.DataFrame) -> list[str]:
    """Per-row RGB hex colour from the provenance counts; grey for what was not measured."""
    colors: list[str] = []
    for state, total, combined, unit, integration in zip(
        sub["State"],
        sub["TotalLines"],
        sub["CombinedCovered"],
        sub["UnitCovered"],
        sub["IntegrationCovered"],
    ):
        if state != "measured" or total <= 0:
            colors.append(_UNMEASURED)
            continue
        r = float(1.0 - _ease(integration / total))
        g = float(_ease(combined / total))
        b = float(1.0 - _ease(unit / total))
        r, g, b = (max(0.0, min(1.0, v)) for v in (r, g, b))
        colors.append(f"#{int(r * 255):02X}{int(g * 255):02X}{int(b * 255):02X}")
    return colors


def _pct(covered: int, total: int, measured: bool = True) -> str:
    """One-decimal percent, or an em dash when not measured or nothing to cover."""
    if not measured or total <= 0:
        return "—"
    return f"{covered / total * 100.0:.1f}%"


def _render_one(project: str, project_node: pd.Series, sub: pd.DataFrame, banner: dict) -> bytes:
    """Render one library's provenance icicle SVG.

    Args:
        project: The library (also the icicle root node id).
        project_node: The library's Project-level row (its totals head the chart).
        sub: The library's drawn rows (Size > 0): Project, Directory, File, Method.
        banner: The run's ReportBanner.

    Returns:
        SVG image bytes.
    """
    unit_measured = bool(project_node["UnitMeasured"])
    integration_measured = bool(project_node["IntegrationMeasured"])

    tile_text = []
    hover = []
    for row in sub.itertuples():
        tl = int(row.TotalLines)
        if row.State != "measured":
            tile_text.append(f"<i>{row.State}</i>")
            hover.append(
                f"<b>{row.Label}</b><br>Level: {row.Level}<br>"
                f"<i>{row.State}: no report instrumented it</i><br>{int(row.Size):,} source lines"
            )
            continue
        c = _pct(row.CombinedCovered, tl)
        u = _pct(row.UnitCovered, tl, unit_measured)
        i = _pct(row.IntegrationCovered, tl, integration_measured)
        tile_text.append(f"C {c}  U {u}  I {i}")
        hover.append(
            f"<b>{row.Label}</b><br>Level: {row.Level}<br>"
            f"Combined: {c} ({int(row.CombinedCovered):,}/{tl:,})<br>"
            f"Unit: {u} ({int(row.UnitCovered):,}/{tl:,})<br>"
            f"Integration: {i} ({int(row.IntegrationCovered):,}/{tl:,})<br>"
            f"Peer: {_pct(row.PeerCovered, tl)} ({int(row.PeerCovered):,}/{tl:,})<br>"
            f"Branches: unit {_pct(row.UnitBranchesCovered, row.BranchesValid, unit_measured)}, "
            f"combined {_pct(row.CombinedBranchesCovered, row.BranchesValid)} of {int(row.BranchesValid):,}<br>"
            f"Line hits: {int(row.LineHits):,}"
            + (f"<br>Excludes: {row.ExcludedBy}" if isinstance(row.ExcludedBy, str) and row.ExcludedBy else "")
        )

    fig = go.Figure(
        go.Icicle(
            ids=sub["Id"].tolist(),
            labels=sub["Label"].tolist(),
            parents=sub["ParentId"].tolist(),
            values=sub["Size"].tolist(),
            branchvalues="total",
            text=hover,
            hovertemplate="%{text}<extra></extra>",
            customdata=tile_text,
            texttemplate="<b>%{label}</b><br>%{customdata}",
            marker=dict(colors=_provenance_colors(sub), line=dict(color="#202020", width=1)),
            tiling=dict(orientation="h"),
        )
    )

    tl = int(project_node["TotalLines"])
    if project_node["State"] == "measured":
        summary = (
            f"Combined {_pct(project_node['CombinedCovered'], tl)} · "
            f"Unit {_pct(project_node['UnitCovered'], tl, unit_measured)} · "
            f"Integration {_pct(project_node['IntegrationCovered'], tl, integration_measured)} · "
            f"Peer {_pct(project_node['PeerCovered'], tl)} · "
            f"Branches {_pct(project_node['CombinedBranchesCovered'], project_node['BranchesValid'])} combined, "
            f"{_pct(project_node['UnitBranchesCovered'], project_node['BranchesValid'], unit_measured)} unit"
            f" — {tl:,} coverable lines"
        )
    else:
        summary = f"{project_node['State']}: no report instrumented this library — {int(project_node['Size']):,} source lines"

    notes = [summary] + list(banner.get("Lines", []))
    notes += [f"<span style='color:#FF6B6B'>{w}</span>" for w in banner.get("Warnings", [])]

    # The banner is an annotation, not the title: kaleido derives a scratch
    # file name from the title.
    fig.update_layout(
        title=dict(text=f"{project} — Provenance Coverage Icicle", font=dict(size=18, color="#E0E0E0"), y=0.995, yanchor="top"),
        annotations=[
            dict(
                text="<br>".join(notes),
                xref="paper", yref="paper", x=0.0, y=1.0,
                xanchor="left", yanchor="bottom", yshift=4,
                align="left", showarrow=False, font=dict(size=14, color="#C8C8C8"),
            )
        ],
        margin=dict(l=20, r=20, t=50 + 20 * len(notes), b=20),
        paper_bgcolor="#1A1A1A",
        plot_bgcolor="#1A1A1A",
        width=3840,
        height=2160,
    )

    _add_legend(fig)

    return pio.to_image(fig, format="svg")


@step(inputs=["ProvenanceIcicleNode", "ReportBanner"], outputs="ProvenanceCoverageIcicles", cacheable=True)
def generate_provenance_coverage_icicle(nodes: pd.DataFrame, banner: dict) -> dict[str, bytes]:
    """Render one provenance-encoded icicle SVG per library.

    Args:
        nodes: All provenance icicle nodes (Project, Directory, File, Method)
               produced by BuildProvenanceIcicleStep.
        banner: The run's ReportBanner (Lines, Warnings), printed under each title.

    Returns:
        Dict mapping "{library}.svg" → SVG bytes. The C# DirectoryStorageAdapter
        writes each entry to the configured icicles output directory.
    """
    projects_df = nodes[nodes["Level"] == "Project"]
    logger.info(
        f"[generate_provenance_coverage_icicle] rendering {len(projects_df)} library icicles"
    )

    out: dict[str, bytes] = {}
    for _, project_node in projects_df.iterrows():
        project = project_node["Id"]

        # The library's nodes with an area: the root plus "{library}::…" descendants.
        sub = nodes[
            ((nodes["Id"] == project) | (nodes["Id"].str.startswith(project + "::")))
            & (nodes["Size"] > 0)
        ]
        if len(sub) <= 1:
            logger.warning(
                f"[generate_provenance_coverage_icicle] nothing to draw for {project}; skipping"
            )
            continue

        out[f"{project}.svg"] = _render_one(project, project_node, sub, banner)

    return out
