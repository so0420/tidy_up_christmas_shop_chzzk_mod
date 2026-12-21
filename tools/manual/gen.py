import json, os, sys, html
root = sys.argv[1]
E = json.load(open(os.path.join(root, "shared/effects.json"), encoding="utf-8"))
E = E["effects"] if isinstance(E, dict) else E
img_dir = os.path.join(root, "docs/manual_img")

# id: (쉬운 설명, 조건/팁, 상태)  상태: ok(보임) | feel(직접 느껴야 함) | need(조건 필요)
FX = {
 "invert_move": ("W 를 누르면 뒤로, A 를 누르면 오른쪽으로! 앞뒤·좌우가 뒤바뀌어요.", "움직여 봐야 느껴져요.", "feel"),
 "invert_look": ("마우스를 위로 올리면 아래를 봐요. 시점 방향이 반대가 돼요.", "마우스를 움직여 봐야 느껴져요.", "feel"),
 "slow": ("발에 모래주머니를 단 것처럼 느릿느릿 걸어요.", "움직여 봐야 느껴져요.", "feel"),
 "fast": ("너무 빨라서 원하는 자리에 서기가 힘들어요.", "움직여 봐야 느껴져요.", "feel"),
 "low_gravity": ("달에 온 것처럼 둥실. 점프가 아주 높아져요.", "점프해 봐야 느껴져요.", "feel"),
 "jumpy": ("가만히 있어도 혼자 콩콩 뛰어요.", "바닥에 서 있을 때 뛰어요.", "ok"),
 "no_jump": ("점프 키를 눌러도 안 뛰어요.", "점프해 봐야 느껴져요.", "feel"),
 "freeze": ("꽁꽁 얼어서 한동안 못 움직여요.", "짧게 쓰는 게 재밌어요 (기본 5초).", "ok"),
 "spin": ("화면이 혼자 빙글빙글 돌아가요.", "", "ok"),
 "drunk": ("화면이 술 취한 듯 일렁이고 걸음도 비틀거려요.", "", "ok"),
 "shake": ("지진 난 것처럼 화면이 덜덜 흔들려요.", "다른 효과와 같이 쓰면 분위기가 살아요.", "ok"),
 "fisheye": ("시야가 엄청 넓어져서 모든 게 휘어 보여요.", "", "ok"),
 "zoom": ("망원경으로 보듯 확대돼서 주변이 안 보여요.", "", "ok"),
 "flip": ("화면이 거꾸로 뒤집혀요.", "", "ok"),
 "sensitivity": ("마우스를 살짝만 움직여도 휙휙 돌아가요.", "마우스를 움직여 봐야 느껴져요.", "feel"),
 "tiny": ("키가 작아져서 선반 위가 안 보여요.", "", "ok"),
 "one_hand": ("한 번에 물건을 1개밖에 못 들어요.", "효과 중에 물건을 새로 집을 때 걸려요. 오른쪽 아래 숫자는 그대로라 화면으로는 잘 안 보여요.", "need"),
 "darkness": ("불이 꺼진 것처럼 화면이 거의 깜깜해져요.", "", "ok"),
 "tunnel": ("가운데 동그란 부분만 보여요.", "", "ok"),
 "sound_spam": ("게임 효과음이 정신없이 마구 울려요.", "소리만 나는 효과예요. 방송 소리로 확인하세요.", "feel"),
 "hide_hud": ("정리율, 재화, 손 표시 같은 게임 UI가 사라져요.", "튜토리얼 목표 창과 후원 알림은 남아요.", "ok"),
 "timescale": ("게임 시간이 느려지거나 빨라져요. (실험적)", "멀티에서는 사람마다 어긋날 수 있어요.", "feel"),
 "snow_screen": ("화면에 눈뭉치가 철퍼덕! 앞이 가려져요.", "", "ok"),
 "snowballs": ("사방에서 눈덩이가 날아와요.", "", "ok"),
 "drop_all": ("들고 있던 물건을 전부 툭 떨어뜨려요.", "손에 물건을 들고 있을 때만 일어나요. 빈손이면 아무 일도 없어요.", "need"),
 "throw_all": ("들고 있던 물건을 앞으로 하나씩 휙휙 던져요.", "손에 물건을 들고 있을 때만 일어나요.", "need"),
 "teleport_start": ("레벨 시작 위치로 순간이동해요.", "이미 시작 지점 근처면 차이가 작아요.", "ok"),
 "confetti": ("색종이가 펑펑 쏟아져요. 축하용으로도 좋아요.", "", "ok"),
 "indoor_snow": ("가게 안에 눈이 내려요.", "스노우글로브가 있는 레벨에서만 돼요.", "ok"),
 "skill": ("게임 스킬 하나를 바로 써요. 기본은 통찰(Insight).", "스킬마다 게임이 정한 사용 조건이 있어요.", "ok"),
 "auto_place": ("들고 있는 물건을 알아서 제자리에 넣어 줘요. (도움)", "손에 물건을 들고 있을 때만 일어나요.", "need"),
 "reshuffle": ("가게 전체를 처음처럼 다시 어지럽혀요. 가장 강한 방해예요.", "튜토리얼 중에는 게임이 막아요. 효과 설정에서 '튜토리얼 중에도 실행'을 켜면 돼요.", "ok"),
 "scatter_misplaced": ("엉뚱한 칸에 들어간 물건을 바닥에 흩뿌려요.", "잘못 넣은 물건이 있어야 변화가 보여요. 튜토리얼 중에는 막혀요.", "need"),
 "untidy": ("정리해 둔 물건을 꺼내서 바닥에 흩뿌려요.", "정리된 물건이 있어야 해요. 튜토리얼 중에는 막혀요.", "ok"),
 "item_quake": ("주변 바닥의 물건들이 들썩 튀어 올라요. (실험적)", "주변 바닥에 물건이 있어야 해요.", "ok"),
 "money": ("가게 재화를 빼거나(음수) 더해요.", "0 아래로는 안 내려가요. 재화가 0이면 빼기는 티가 안 나요.", "need"),
 "cat_help": ("가게 고양이가 와서 정리를 도와줘요. (도움)", "고양이가 등장한 진행 단계에서만 돼요.", "need"),
 "tidy_help": ("가까운 물건 몇 개를 제자리에 쏙 정리해 줘요. (도움)", "구원 후원용으로 좋아요.", "ok"),
}
ICON = {"feel": "🎮", "need": "✋"}
KIND = {"timed": ("지속", "k-timed"), "instant": ("즉발", "k-inst"), "world": ("월드", "k-world")}

def fmt(v):
    if isinstance(v, bool): return "켬" if v else "끔"
    if isinstance(v, float) and v.is_integer(): v = int(v)
    return f"{v:,}" if isinstance(v, int) and abs(v) >= 1000 else str(v)

def defaults(e):
    out = []
    for p in e.get("params", []):
        if p.get("type") == "bool": continue
        v = p.get("default")
        if p.get("type") == "select":
            v = next((o[1] for o in p["options"] if o[0] == v), v)
            out.append(f"{p['label']} {v}"); continue
        out.append(f"{p['label']} {fmt(v)}{p.get('unit','')}")
    return " · ".join(out) or "조절값 없음"

def card(e):
    i = e["id"]; easy, tip, st = FX[i]
    k, kc = KIND[e["kind"]]
    img = os.path.exists(os.path.join(img_dir, f"fx_{i}.jpg"))
    if img:
        pic = f'<img src="manual_img/fx_{i}.jpg" alt="">'
    else:
        msg = "직접 해 봐야 느껴지는 효과" if st == "feel" else "조건이 맞을 때 일어나는 효과"
        pic = f'<div class="ph ph-{st}"><span>{ICON[st]}</span>{msg}</div>'
    tipcls = "tip need" if st == "need" else "tip"
    tiph = f'<div class="{tipcls}">{"필요: " if st=="need" else ""}{html.escape(tip)}</div>' if tip else ""
    return f'''<div class="fx"><div class="pic">{pic}<span class="kind {kc}">{k}</span></div>
<div class="body"><div class="t"><b>{html.escape(e["label"])}</b><code>{i}</code></div>
<p>{html.escape(easy)}</p><div class="def">기본 · {html.escape(defaults(e))}</div>{tiph}</div></div>'''

groups = [("timed", "지속 효과", "내 화면·조작에 정해진 시간 동안 걸려요. 같은 효과가 또 오면 시간이 늘어나요. 효과 설정의 '누구에게'로 모두 / 방송하는 사람만 / 한 명 랜덤을 고를 수 있어요."),
          ("instant", "즉발 효과", "한 번 펑! 하고 끝나요. 지속 효과처럼 '누구에게'를 고를 수 있어요."),
          ("world", "월드 효과", "가게 전체에 한 번 일어나고 모두에게 똑같이 보여요. 물건 위치와 재화가 실제 세이브에 남아요.")]
cards = ""
for gi, (kind, title, desc) in enumerate(groups):
    cs = "\n".join(card(e) for e in E if e["kind"] == kind)
    n = sum(1 for e in E if e["kind"] == kind)
    cards += f'<h3 class="grp{' newpage' if gi else ''}"><span>{title}</span><em>{n}종</em></h3><p class="gdesc">{desc}</p><div class="fxgrid">{cs}</div>\n'

tpl = open(sys.argv[2], encoding="utf-8").read()
open(os.path.join(root, "docs/manual.html"), "w", encoding="utf-8").write(tpl.replace("<!--EFFECT_CARDS-->", cards).replace("{{NFX}}", str(len(E))))
print("ok", len(E))
