"""Draws the made-up "photos" used by the development seed (src/HouseChat.Web/seed/sample-pune.json).

They are flat illustrations, not photographs, and each one says "Sample photo" so nobody mistakes
them for a real flat. Run from the repo root:  python tools/make-sample-photos.py
"""
from pathlib import Path

OUT = Path("src/HouseChat.Web/wwwroot/seed-media")
W, H = 1200, 800


def svg(body: str, title: str) -> str:
    return f"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {W} {H}" role="img" aria-label="{title} (sample illustration)">
<title>{title} (sample illustration)</title>
{body}
<g font-family="system-ui, sans-serif" font-size="26" font-weight="600">
<rect x="{W - 230}" y="{H - 62}" width="206" height="42" rx="21" fill="#000" fill-opacity=".45"/>
<text x="{W - 127}" y="{H - 33}" text-anchor="middle" fill="#fff">Sample photo</text>
</g>
</svg>
"""


def window(x, y, w, h, sky="#9fd3f5", frame="#ffffff", sun=True):
    sun_svg = f'<circle cx="{x + w * .75}" cy="{y + h * .3}" r="{min(w, h) * .12}" fill="#ffe08a"/>' if sun else ""
    return f"""<rect x="{x - 12}" y="{y - 12}" width="{w + 24}" height="{h + 24}" rx="6" fill="{frame}"/>
<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="{sky}"/>{sun_svg}
<path d="M{x} {y + h * .78} l{w * .2} -{h * .22} l{w * .18} {h * .12} l{w * .25} -{h * .3} l{w * .37} {h * .4} V{y + h} H{x} Z" fill="#7cc4a4" fill-opacity=".8"/>
<rect x="{x + w / 2 - 6}" y="{y}" width="12" height="{h}" fill="{frame}"/>"""


def room(wall, floor, horizon=560):
    return f'<rect width="{W}" height="{horizon}" fill="{wall}"/><rect y="{horizon}" width="{W}" height="{H - horizon}" fill="{floor}"/>'


def plant(x, y, s=1.0):
    return f"""<g transform="translate({x} {y}) scale({s})">
<path d="M0 0 c-60 -40 -70 -120 -20 -170 c10 60 30 90 20 170 Z" fill="#2f9e6b"/>
<path d="M0 0 c50 -50 90 -110 60 -180 c-30 50 -60 100 -60 180 Z" fill="#43b97f"/>
<path d="M0 0 c-10 -70 0 -150 10 -200 c20 60 10 140 -10 200 Z" fill="#268a5c"/>
<path d="M-45 0 h90 l-12 90 h-66 Z" fill="#c8693b"/></g>"""


def living():
    return svg(room("#f3e6d3", "#c79a6b") + window(130, 110, 380, 300) + f"""
<rect x="700" y="140" width="300" height="200" rx="8" fill="#e8613c" fill-opacity=".85"/>
<rect x="720" y="160" width="260" height="160" rx="4" fill="#f7b267"/>
<path d="M560 470 h520 a30 30 0 0 1 30 30 v90 h-580 v-90 a30 30 0 0 1 30 -30 Z" fill="#2f7bf0"/>
<rect x="570" y="420" width="500" height="90" rx="30" fill="#4b8ff5"/>
<rect x="600" y="440" width="110" height="70" rx="18" fill="#ffd166"/>
<rect x="930" y="440" width="110" height="70" rx="18" fill="#ef476f"/>
<rect x="560" y="590" width="16" height="40" fill="#5b4636"/><rect x="1094" y="590" width="16" height="40" fill="#5b4636"/>
<ellipse cx="600" cy="700" rx="330" ry="55" fill="#e0c3a0"/>
<rect x="430" y="640" width="260" height="22" rx="8" fill="#7a5a43"/>
""" + plant(1140, 560, .9), "Living room")


def bedroom():
    return svg(room("#e7ecf7", "#b98e6a", 540) + window(800, 120, 300, 260, sky="#ffd3a5", sun=True) + f"""
<rect x="140" y="250" width="520" height="190" rx="18" fill="#7c5cff"/>
<rect x="110" y="420" width="600" height="180" rx="16" fill="#fff"/>
<rect x="110" y="470" width="600" height="130" rx="10" fill="#a594ff"/>
<rect x="160" y="380" width="170" height="70" rx="26" fill="#f5f3ff"/>
<rect x="470" y="380" width="170" height="70" rx="26" fill="#f5f3ff"/>
<rect x="110" y="600" width="18" height="60" fill="#5b4636"/><rect x="692" y="600" width="18" height="60" fill="#5b4636"/>
<rect x="760" y="470" width="120" height="130" rx="8" fill="#d9a066"/>
<rect x="800" y="420" width="40" height="50" fill="#ffe08a"/><path d="M780 420 h80 l-15 -50 h-50 Z" fill="#fff4cc"/>
""", "Bedroom")


def kitchen():
    return svg(room("#e3f4ee", "#9aa5ad", 520) + window(450, 90, 300, 190, sun=False) + f"""
<rect x="60" y="80" width="330" height="200" rx="8" fill="#0f9d77"/>
<rect x="810" y="80" width="330" height="200" rx="8" fill="#0f9d77"/>
<line x1="225" y1="80" x2="225" y2="280" stroke="#0b7a5c" stroke-width="6"/>
<line x1="975" y1="80" x2="975" y2="280" stroke="#0b7a5c" stroke-width="6"/>
<rect x="40" y="400" width="1120" height="40" fill="#f4f1ea"/>
<rect x="40" y="440" width="1120" height="230" fill="#14805f"/>
<g fill="#0b6a4f">{"".join(f'<rect x="{70 + i * 180}" y="460" width="160" height="190" rx="6"/>' for i in range(6))}</g>
<g fill="#cfe9df">{"".join(f'<rect x="{135 + i * 180}" y="540" width="30" height="8" rx="4"/>' for i in range(6))}</g>
<rect x="520" y="370" width="160" height="30" rx="6" fill="#5f6b73"/>
<circle cx="250" cy="370" r="26" fill="#e8613c"/><rect x="236" y="330" width="28" height="18" fill="#e8613c"/>
<rect x="880" y="320" width="70" height="80" rx="10" fill="#ffd166"/>
""", "Kitchen")


def balcony():
    sky = f'<rect width="{W}" height="{H}" fill="#8fc8f2"/><circle cx="960" cy="150" r="70" fill="#ffe08a"/>'
    towers = "".join(
        f'<rect x="{x}" y="{y}" width="{w}" height="{H}" fill="{c}"/>' +
        "".join(f'<rect x="{x + 14 + j * 30}" y="{y + 20 + k * 40}" width="16" height="22" fill="#e9f3fb" fill-opacity=".8"/>'
                for j in range(max(1, (w - 20) // 30)) for k in range((520 - y) // 40))
        for x, y, w, c in [(40, 260, 160, "#5f7d8a"), (230, 180, 140, "#4f7383"), (400, 300, 190, "#6c8a96"),
                           (640, 220, 150, "#4f7383"), (820, 280, 170, "#5f7d8a"), (1020, 200, 150, "#6c8a96")])
    return svg(sky + towers + f"""
<rect y="520" width="{W}" height="{H - 520}" fill="#d8c3a5"/>
<rect y="500" width="{W}" height="24" fill="#f4f1ea"/>
<g fill="#f4f1ea">{"".join(f'<rect x="{20 + i * 60}" y="524" width="14" height="150"/>' for i in range(20))}</g>
<rect y="670" width="{W}" height="20" fill="#f4f1ea"/>
""" + plant(140, 700, .8) + plant(1060, 700, .7), "Balcony view")


def exterior():
    sky = f'<rect width="{W}" height="{H}" fill="#bfe3ff"/>'
    def tower(x, w, top, c):
        rows = "".join(f'<rect x="{x + 16 + j * 36}" y="{top + 24 + k * 44}" width="22" height="26" fill="#e7f1fa"/>'
                       for j in range((w - 24) // 36) for k in range((640 - top) // 44))
        return f'<rect x="{x}" y="{top}" width="{w}" height="{640 - top}" fill="{c}"/>{rows}<rect x="{x - 8}" y="{top - 14}" width="{w + 16}" height="18" fill="#2b4450"/>'
    return svg(sky + tower(120, 280, 120, "#2f7bf0") + tower(470, 260, 200, "#4b8ff5") + tower(800, 300, 90, "#2f7bf0") + f"""
<rect y="640" width="{W}" height="{H - 640}" fill="#6fbf73"/>
<rect x="0" y="690" width="{W}" height="40" fill="#c9c2b6"/>
""" + plant(80, 690, .6) + plant(1130, 690, .6), "Building exterior")


def bathroom():
    tiles = "".join(f'<rect x="{x}" y="{y}" width="78" height="78" fill="#e0f2fe" stroke="#bae0f7" stroke-width="2"/>'
                    for x in range(0, W, 80) for y in range(0, 560, 80))
    return svg(tiles + f"""<rect y="560" width="{W}" height="{H - 560}" fill="#94a3b8"/>
<rect x="140" y="380" width="520" height="200" rx="40" fill="#fff"/><rect x="170" y="400" width="460" height="40" rx="20" fill="#7cc8f2"/>
<rect x="820" y="160" width="220" height="280" rx="110" fill="#d4ecf9" stroke="#fff" stroke-width="14"/>
<rect x="790" y="460" width="280" height="40" rx="8" fill="#fff"/><rect x="840" y="500" width="180" height="120" rx="10" fill="#e0457b"/>
""", "Bathroom")


PHOTOS = {
    "living-1.svg": living, "bedroom-1.svg": bedroom, "kitchen-1.svg": kitchen,
    "balcony-1.svg": balcony, "exterior-1.svg": exterior, "bathroom-1.svg": bathroom,
}

if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    for name, draw in PHOTOS.items():
        (OUT / name).write_text(draw(), encoding="utf-8")
        print("wrote", OUT / name)
