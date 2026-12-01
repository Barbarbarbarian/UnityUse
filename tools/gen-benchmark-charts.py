"""Generate the README benchmark comparison charts (anonymized competitors).

Source of truth: UnityHarnessBenchmark runs/atp-r2/ROUNDS-STATS.md (n=3 cross-round
report, run3-16/17/18). Token chart uses the n=3 per-form means; the tool-call-round
chart uses the run3-18 single-round aperture (the report publishes no n=3 round means).
Competitors are anonymized as Alt A-D with a fixed mapping (A=coplay, B=ivanmurzak,
C=funplay, D=unity-skills) consistent across both charts.

Usage: python tools/gen-benchmark-charts.py   (writes Docs/Img/bench-*.png)
"""
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import Patch
from pathlib import Path

NOVA_COLOR = "#2d7d46"   # matches the README mermaid NovaUnityUse class fill
ALT_COLOR = "#9aa0a6"

def bar_chart(values, labels, title, ylabel, out, format_value):
    colors = [NOVA_COLOR if not lbl.startswith("Alt") else ALT_COLOR for lbl in labels]
    fig, ax = plt.subplots(figsize=(7.2, 4.2), dpi=200)
    bars = ax.bar(labels, values, color=colors, width=0.62)
    for b, v in zip(bars, values):
        ax.annotate(format_value(v), (b.get_x() + b.get_width() / 2, v),
                    ha="center", va="bottom", fontsize=11,
                    xytext=(0, 3), textcoords="offset points")
    ax.set_title(title, fontsize=13, pad=12)
    ax.set_ylabel(ylabel, fontsize=11)
    ax.set_ylim(0, max(values) * 1.14)
    ax.grid(axis="y", alpha=0.25, linewidth=0.6)
    ax.set_axisbelow(True)
    for side in ("top", "right"):
        ax.spines[side].set_visible(False)
    ax.tick_params(labelsize=11)
    ax.legend(handles=[Patch(facecolor=NOVA_COLOR, label="NovaUnityUse"),
                       Patch(facecolor=ALT_COLOR, label="Alternatives")],
              fontsize=10, frameon=False)
    fig.tight_layout()
    fig.savefig(out)
    plt.close(fig)
    print("wrote", out)

OUT = Path(__file__).resolve().parent.parent / "Docs" / "Img"
OUT.mkdir(exist_ok=True)

# n=3 per-form token means (ROUNDS-STATS.md table 1), millions
tokens_m = [
    ("CLI", 9.420774), ("MCP", 8.423566), ("DSH", 10.851779),
    ("Alt A", 17.956786), ("Alt B", 16.671352), ("Alt C", 23.610044), ("Alt D", 24.453674),
]
bar_chart([v for _, v in tokens_m], [l for l, _ in tokens_m],
          "ATP synthase scene-build benchmark: tokens per chain (n=3 mean)",
          "Tokens (millions)", OUT / "bench-tokens.png",
          lambda v: f"{v:.1f}M")

# host tool-call rounds, n=3 per-form means (ROUNDS-STATS.md: total rounds matrix)
rounds = [
    ("CLI", 65.3), ("MCP", 58.3), ("DSH", 74.3),
    ("Alt A", 118.0), ("Alt B", 113.0), ("Alt C", 137.7), ("Alt D", 139.3),
]
bar_chart([v for _, v in rounds], [l for l, _ in rounds],
          "Tool-call rounds per chain (n=3 mean)",
          "Host tool-call rounds (n=3 mean)", OUT / "bench-rounds.png",
          lambda v: f"{v:.1f}")
