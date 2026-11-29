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


def tower(x, w, top, c, ground=640, lit="#e7f1fa"):
    rows = "".join(f'<rect x="{x + 16 + j * 36}" y="{top + 24 + k * 44}" width="22" height="26" fill="{lit}"/>'
                   for j in range((w - 24) // 36) for k in range((ground - top - 20) // 44))
    return f'<rect x="{x}" y="{top}" width="{w}" height="{ground - top}" fill="{c}"/>{rows}<rect x="{x - 8}" y="{top - 14}" width="{w + 16}" height="18" fill="#2b4450"/>'


def exterior(main="#2f7bf0", light="#4b8ff5", sky="#bfe3ff", title="Building exterior", layout=((120, 280, 120), (470, 260, 200), (800, 300, 90))):
    towers = "".join(tower(x, w, top, main if i % 2 == 0 else light) for i, (x, w, top) in enumerate(layout))
    return svg(f'<rect width="{W}" height="{H}" fill="{sky}"/>' + towers + f"""
<rect y="640" width="{W}" height="{H - 640}" fill="#6fbf73"/>
<rect x="0" y="690" width="{W}" height="40" fill="#c9c2b6"/>
""" + plant(80, 690, .6) + plant(1130, 690, .6), title)


def construction(title="Construction site", floors_done=9, crane_x=860):
    sky = f'<rect width="{W}" height="{H}" fill="#cfe6f7"/>'
    slab = "".join(f'<rect x="300" y="{620 - i * 46}" width="420" height="10" fill="#9aa5ad"/>' for i in range(floors_done))
    cols = "".join(f'<rect x="{310 + j * 100}" y="{630 - floors_done * 46}" width="14" height="{floors_done * 46}" fill="#b8c0c6"/>' for j in range(5))
    walls = "".join(f'<rect x="300" y="{620 - i * 46 + 10}" width="420" height="36" fill="#d9a066" fill-opacity=".85"/>' for i in range(max(0, floors_done - 5)))
    scaffold = "".join(f'<line x1="{730 + j * 22}" y1="{630 - floors_done * 46}" x2="{730 + j * 22}" y2="640" stroke="#e8a33c" stroke-width="4"/>' for j in range(3))
    top = 630 - floors_done * 46
    crane = f"""<rect x="{crane_x}" y="120" width="22" height="520" fill="#f2b705"/>
<g stroke="#c48f00" stroke-width="3">{"".join(f'<line x1="{crane_x}" y1="{140 + k * 40}" x2="{crane_x + 22}" y2="{160 + k * 40}"/>' for k in range(12))}</g>
<rect x="{crane_x - 420}" y="110" width="560" height="18" fill="#f2b705"/>
<rect x="{crane_x + 80}" y="128" width="60" height="40" fill="#5f6b73"/>
<line x1="{crane_x - 300}" y1="128" x2="{crane_x - 300}" y2="{top - 40}" stroke="#333" stroke-width="3"/>
<rect x="{crane_x - 330}" y="{top - 40}" width="60" height="30" fill="#7a5a43"/>"""
    return svg(sky + walls + slab + cols + scaffold + crane + f"""
<rect y="640" width="{W}" height="{H - 640}" fill="#b59b7c"/>
<path d="M40 640 l60 -50 l60 50 Z M980 640 l80 -70 l80 70 Z" fill="#9c8466"/>
<rect x="100" y="660" width="140" height="50" rx="6" fill="#e8613c"/><circle cx="130" cy="715" r="16" fill="#333"/><circle cx="210" cy="715" r="16" fill="#333"/>
""", title)


def clubhouse():
    return svg(f'<rect width="{W}" height="{H}" fill="#bfe8ff"/>' + f"""
<rect x="600" y="230" width="520" height="260" fill="#f4f1ea"/>
<path d="M570 240 L860 120 L1150 240 Z" fill="#e8613c"/>
<g fill="#7cc8f2">{"".join(f'<rect x="{640 + i * 120}" y="300" width="80" height="120" rx="4"/>' for i in range(4))}</g>
<rect y="490" width="{W}" height="{H - 490}" fill="#e9dcc6"/>
<rect x="80" y="540" width="760" height="200" rx="30" fill="#3fb3e8"/>
<path d="M120 600 q60 -20 120 0 t120 0 t120 0 t120 0 t120 0" stroke="#a9e3fa" stroke-width="8" fill="none"/>
<path d="M140 680 q60 -20 120 0 t120 0 t120 0 t120 0" stroke="#a9e3fa" stroke-width="8" fill="none"/>
<g fill="#fff"><rect x="900" y="600" width="170" height="20" rx="6"/><rect x="900" y="660" width="170" height="20" rx="6"/></g>
<rect x="960" y="520" width="12" height="80" fill="#7a5a43"/><path d="M900 530 q66 -70 132 0 Z" fill="#ffd166"/>
""" + plant(1150, 700, .6), "Clubhouse and pool")


def garden():
    return svg(f'<rect width="{W}" height="{H}" fill="#c8ecff"/><rect y="430" width="{W}" height="{H - 430}" fill="#7cc86f"/>' + f"""
<path d="M0 470 q300 -60 600 0 t600 0 V{H} H0 Z" fill="#6bbb5f"/>
<rect x="150" y="330" width="16" height="260" fill="#e8613c"/><rect x="430" y="330" width="16" height="260" fill="#e8613c"/>
<rect x="140" y="320" width="316" height="20" rx="8" fill="#d14b27"/>
<line x1="230" y1="340" x2="230" y2="500" stroke="#555" stroke-width="4"/><line x1="290" y1="340" x2="290" y2="500" stroke="#555" stroke-width="4"/>
<rect x="215" y="500" width="90" height="14" rx="4" fill="#2f7bf0"/>
<path d="M620 600 L760 380 L800 380 L800 600 Z" fill="#ffd166"/><rect x="800" y="380" width="16" height="220" fill="#d98a00"/>
<path d="M800 380 h60 v20 h-60 Z" fill="#d98a00"/>
<circle cx="1020" cy="330" r="120" fill="#2f9e6b"/><rect x="1005" y="420" width="30" height="180" fill="#7a5a43"/>
<circle cx="980" cy="290" r="60" fill="#43b97f"/>
""", "Garden and play area")


def gym():
    return svg(room("#e2e8f0", "#475569", 560) + window(760, 110, 340, 260, sun=False) + f"""
<rect x="120" y="420" width="420" height="40" rx="10" fill="#1e293b"/>
<rect x="140" y="380" width="380" height="40" rx="10" fill="#334155"/>
<rect x="480" y="300" width="20" height="120" fill="#64748b"/><rect x="430" y="290" width="120" height="16" rx="6" fill="#64748b"/>
<g fill="#e0457b"><rect x="620" y="560" width="30" height="80" rx="6"/><rect x="760" y="560" width="30" height="80" rx="6"/></g>
<rect x="650" y="590" width="110" height="18" fill="#94a3b8"/>
<g fill="#7c5cff"><circle cx="980" cy="620" r="36"/><circle cx="1080" cy="620" r="36"/></g>
<rect x="980" y="612" width="100" height="16" fill="#94a3b8"/>
""", "Gym")


def bathroom():
    tiles = "".join(f'<rect x="{x}" y="{y}" width="78" height="78" fill="#e0f2fe" stroke="#bae0f7" stroke-width="2"/>'
                    for x in range(0, W, 80) for y in range(0, 560, 80))
    return svg(tiles + f"""<rect y="560" width="{W}" height="{H - 560}" fill="#94a3b8"/>
<rect x="140" y="380" width="520" height="200" rx="40" fill="#fff"/><rect x="170" y="400" width="460" height="40" rx="20" fill="#7cc8f2"/>
<rect x="820" y="160" width="220" height="280" rx="110" fill="#d4ecf9" stroke="#fff" stroke-width="14"/>
<rect x="790" y="460" width="280" height="40" rx="8" fill="#fff"/><rect x="840" y="500" width="180" height="120" rx="10" fill="#e0457b"/>
""", "Bathroom")


PHOTOS = {
    # Homes
    "living-1.svg": living, "bedroom-1.svg": bedroom, "kitchen-1.svg": kitchen,
    "balcony-1.svg": balcony, "exterior-1.svg": exterior, "bathroom-1.svg": bathroom,
    # Projects: one exterior per colour so each project looks different, plus site and amenity shots
    "exterior-coral.svg": lambda: exterior("#e8613c", "#f08a65", "#ffe1d1"),
    "exterior-violet.svg": lambda: exterior("#7c5cff", "#9b84ff", "#e5e0ff", layout=((160, 260, 160), (520, 300, 80), (900, 220, 220))),
    "exterior-amber.svg": lambda: exterior("#d98a00", "#f2a516", "#fff0c9", "Artist's impression", ((100, 320, 60), (520, 320, 110), (940, 200, 260))),
    "exterior-teal.svg": lambda: exterior("#0f9d77", "#2fbf94", "#d4f5ea", layout=((260, 300, 240), (680, 300, 240))),
    "exterior-slate.svg": lambda: exterior("#4f7383", "#6b8e9c", "#dbe7ec", layout=((80, 240, 160), (380, 240, 120), (680, 240, 200), (980, 160, 240))),
    "construction-1.svg": lambda: construction("Slab casting", 12, 860),
    "construction-2.svg": lambda: construction("Early construction", 4, 760),
    "clubhouse-1.svg": clubhouse, "garden-1.svg": garden, "gym-1.svg": gym,
}

if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    for name, draw in PHOTOS.items():
        (OUT / name).write_text(draw(), encoding="utf-8")
        print("wrote", OUT / name)
