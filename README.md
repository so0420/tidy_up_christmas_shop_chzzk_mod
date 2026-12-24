# ChzzkChaos — Tidy Up Christmas Shop 후원 연동 모드

치지직 후원이 들어오면 게임 안에서 방해(또는 도움) 효과가 실행되는 BepInEx 5 플러그인.

| 폴더 | 내용 |
| --- | --- |
| `mod/ChzzkChaos/` | 플러그인 소스 |
| `installer/` | 설치기 (WPF, exe 하나에 모드·BepInEx 내장). 설치/삭제, 치지직 연결, 후원 규칙 편집, 공유 |
| `shared/effects.json` | 효과 목록 (이름, 설명, 파라미터 기본값·범위). 모드와 설치기가 함께 쓴다 |
| `shared/default-settings.json` | 기본 설정 (규칙 포함). 모드와 설치기가 함께 쓴다 |
| `settings/settings.json`, `tools/push_settings.py` | (선택) 원격 설정 주소를 쓸 때의 CDN 사본과 업로드 스크립트 |

## 설치

사용자용 설명서(효과별 조건 포함): [`docs/manual.pdf`](docs/manual.pdf) (원본 `docs/manual.html`, 다시 만들기: `python tools/manual/gen.py . tools/manual/template.html` 후 Edge 로 PDF 인쇄)

`ChzzkChaosInstaller.exe` 를 실행한다. 왼쪽 메뉴 순서대로 하면 된다.

1. **설치** — 게임 폴더를 자동으로 찾는다. **설치하기** 를 누르면 BepInEx(모드 로더)와 모드가 들어간다.
   **삭제** 는 모드를 지우고, 체크하면 BepInEx 와 규칙·채널 설정까지 지워 원래 상태로 되돌린다.
2. **치지직 연결** — 내 방송 주소(`https://chzzk.naver.com/live/채널ID`)를 붙여넣고 **확인** → **저장**.
   확인은 채널 이름·방송 상태를 보여 주고 실제 채팅방 접속까지 해 본다. 로그인이나 키는 필요 없다.
   스튜디오 알림 설정의 채팅창 주소(`https://chzzk.naver.com/chat/…`)도 된다. 받을 후원 종류(채팅/영상/미션/파티)와
   스튜디오 "테스트 후원" 수신 여부도 여기서 고른다.
3. **후원 규칙** — 금액별로 일어날 일을 정한다. 확률(가중치·%), 묶음, 꽝, 뽑을 개수, 규칙 실행 확률을 화면에서 고치고,
   각 항목의 실제 확률이 바로 계산되어 보인다. ⚙ 를 누르면 그 규칙에서만 쓸 지속 시간 등을 바꿀 수 있다.
   **이 금액으로 게임에서 테스트** 를 누르면 켜져 있는 게임이 바로 실행한다.
4. **효과 설정** — 효과별 기본값(지속 시간, 세기, 대상 등)과 켜기/끄기. 효과마다 **테스트** 버튼이 있다.
5. **알림 · 기타** — 모드 전체 켜기/끄기, 알림 문구·시간, 후원 사이 간격.
6. **공유** — 멀티에서 모두 같은 규칙을 쓰도록 설정을 **공유 코드**(한 줄 글자) 또는 **.json 파일**로 내보내고 불러온다.
   채널 주소는 들어가지 않는다.
7. **JSON 직접 편집** — 화면에 없는 것(묶음 안의 묶음 등)은 여기서 고친다.

- 고친 내용은 자동으로 `게임폴더/BepInEx/config/ChzzkChaos.settings.json` 에 저장되고, 게임이 켜져 있으면 1초 안에 반영된다.
  채널 주소를 바꿔도 게임이 몇 초 안에 다시 연결한다.
- 방송을 안 하는 사람은 채널 주소를 비워 둔다. 모드만 설치되어 있으면 다른 사람이 받은 후원 효과도 보인다.
  함께 방송하는 사람은 각자 자기 주소를 넣으면 각자 받은 후원이 모두에게 적용된다.
- 서명되지 않은 exe 라서 Windows SmartScreen 경고가 뜰 수 있다 (추가 정보 → 실행).
- 손으로 설치하려면: BepInEx 5 (win x64) 를 게임 폴더에 풀고 `ChzzkChaos.dll` 을 `BepInEx/plugins/ChzzkChaos/` 에 넣는다.

게임 안에서 `F8` 로 테스트 메뉴를 연다 (↑↓ PgUp PgDn 이동, Enter 실행). 치지직/설정/멀티 상태도 여기서 보인다.

## 동작 구조

```
치지직 채팅 소켓 (비공식, 익명 READ 접속) → 후원 받은 사람의 게임(모드)
      → ChzzkChaos.settings.json 의 rules 로 효과 결정 (확률은 여기서 한 번 뽑음)
      → 솔로: 바로 실행
      → 멀티: 호스트를 거쳐 모드를 설치한 전원에게 전달 (게임의 네트워크 채널 사용)
```

- 치지직 연결: 채널 ID → `api.chzzk.naver.com/polling/v3/channels/{id}/live-status` 로 채팅방(chatChannelId) →
  `comm-api.game.naver.com/nng_main/v1/chats/access-token` → `wss://kr-ss{1..10}.chat.naver.com/chat` 에 cmd 100(READ) 접속 →
  cmd 93102 중 `msgTypeCode 10`(후원)을 받는다. 20초마다 ping, 방송이 다시 시작되어 채팅방이 바뀌면 다시 붙는다.
  방송이 꺼져 있어도 마지막 채팅방에 붙어 기다린다. 성인/권한 방송은 쿠키가 필요해서 지원하지 않는다.
- 후원자 이름은 익명 후원이면 "익명", 스튜디오 테스트 후원이면 "테스트" 로 표시된다.
- 레벨 밖(메뉴/로딩)에서 들어온 후원은 대기했다가 레벨에 들어가면 실행된다 (`queue.maxHoldSeconds` 초가 지나면 버림).

## settings.json 쓰는 법

보통은 설치기에서 고치면 된다. 직접 고칠 때의 형식은 아래와 같다.

- 기본 위치: `게임폴더/BepInEx/config/ChzzkChaos.settings.json` (없으면 모드가 기본값으로 만든다). 1초마다 바뀌었는지 보고 다시 읽는다.
- (선택) 원격 주소: cfg 의 `[Settings] RemoteUrl` 에 주소를 적으면 그 주소를 `pollSeconds` 초마다 읽는다 (설치기 "알림 · 기타" 맨 아래).
  `python tools/push_settings.py` 로 `settings/settings.json` 을 CDN 에 올릴 수 있다. 원격 주소는 **공개**이므로 비밀값을 넣지 말 것.
- JSON 이 깨져 있으면 게임은 직전 설정을 유지한다. 파일이 비어 있으면 내장 기본값을 쓴다.

### 최상위 항목

| 키 | 기본값 | 설명 |
| --- | --- | --- |
| `enabled` | `true` | `false` 면 후원이 와도 아무 효과도 실행하지 않는다 (전체 끄기) |
| `pollSeconds` | `5` | 원격 주소를 쓸 때 다시 읽는 주기 (최소 2). 로컬 파일은 1초마다 확인 |
| `matchMode` | `"highest"` | `highest`: 금액에 맞는 규칙 중 `min` 이 가장 큰 것 하나 / `all`: 맞는 규칙 전부 |
| `alert.enabled` | `true` | 화면 위쪽 후원 알림 표시 |
| `alert.seconds` | `6` | 알림 표시 시간 |
| `alert.format` | `"{user}님 {amount}치즈 → {effects}"` | 알림 문구. `{user}` `{amount}` `{effects}` `{message}` 사용 가능 |
| `alert.showMessage` | `true` | 후원 메시지를 알림 아래에 함께 표시 |
| `queue.gapSeconds` | `1.5` | 후원과 후원 사이 최소 간격 |
| `queue.maxHoldSeconds` | `600` | 레벨 밖에서 후원을 들고 기다리는 최대 시간 |
| `donation.types` | `["CHAT","VIDEO"]` | 받을 후원 종류. `CHAT` 채팅 후원, `VIDEO` 영상 후원, `MISSION` 미션 개설, `MISSION_PARTICIPATION` 미션 참여, `PARTY` 파티 후원 (합방에서 여러 명의 채널에 같은 후원이 떠도 효과는 한 번만 실행된다. 전원 0.2.3 이상 필요) |
| `donation.acceptTest` | `true` | 치지직 스튜디오의 "테스트 후원" 도 받을지 |
| `rules` | | 금액 → 효과 규칙 목록 (아래) |
| `effects` | | 효과별 기본값 (아래) |
| `test` | | 원격 테스트 (아래) |

### rules — 금액별 규칙

```json
{
  "name": "조작 방해",
  "enabled": true,
  "min": 2000,
  "max": 4999,
  "keyword": "",
  "pick": "random",
  "effects": [
    { "id": "invert_move" },
    { "id": "slow", "duration": 30, "mult": 0.2 },
    { "id": "snowballs", "count": 20, "target": "self" }
  ]
}
```

| 키 | 설명 |
| --- | --- |
| `min` / `max` | 후원 금액 범위 (둘 다 포함). `max` 가 `null` 이면 상한 없음. 정확히 한 금액만 받으려면 둘을 같게 |
| `keyword` | 적으면 후원 메시지에 그 글자가 들어 있을 때만 맞는다 (없거나 `""` 이면 조건 없음) |
| `pick` | `all`: `effects` 전부 실행 / `random`: `weight` 비율로 하나(또는 `count` 개) 뽑기 — 아래 "확률 실행" 참고 |
| `effects` | 실행할 효과 목록. `id` 외에 적은 값은 **그 규칙에서만** 기본값을 덮어쓴다 |
| `enabled` | `false` 면 규칙을 건너뛴다 |

### 확률 실행

규칙의 `effects` 항목마다 확률을 줄 수 있다. 뽑기는 후원을 받은 스트리머의 게임에서 **한 번만** 하고,
뽑힌 결과가 멀티플레이 전원에게 똑같이 전달된다.

**가중치로 하나 뽑기** — `pick: "random"` 에서 `weight` 비율대로 뽑는다 (생략하면 1). 합이 100 일 필요는 없다.

```json
{
  "name": "5000원 확률", "min": 5000, "max": 5000, "pick": "random",
  "effects": [
    { "id": "reshuffle", "weight": 10 },
    { "id": "drop_all",  "weight": 90 }
  ]
}
```
→ 10% 전부 섞기, 90% 전부 떨어뜨리기.

**묶음** — 여러 효과를 한 번에 뽑으려면 `id` 대신 `effects` 를 가진 항목을 쓴다. `label` 은 알림에 표시될 이름.
`effects` 가 빈 묶음은 **꽝** (아무 효과 없이 알림에 이름만 뜸).

```json
"effects": [
  { "label": "대박! 전부 섞기", "weight": 10, "effects": [ { "id": "reshuffle" }, { "id": "shake" } ] },
  { "label": "물건 40개 꺼내기", "weight": 60, "effects": [ { "id": "untidy", "count": 40 } ] },
  { "label": "꽝",              "weight": 30, "effects": [] }
]
```

**각각 따로 확률** — `pick: "all"` 에서 항목에 `chance`(0~100, %) 를 주면 그 확률로만 실행된다. 없는 항목은 항상 실행.

```json
{ "min": 3000, "max": 3000, "pick": "all",
  "effects": [ { "id": "snow_screen" }, { "id": "invert_move", "chance": 25 } ] }
```
→ 눈 범벅은 항상, 이동 반전은 25% 확률로 추가.

**그 밖에**

| 키 | 위치 | 설명 |
| --- | --- | --- |
| `weight` | 효과/묶음 항목 | `pick: "random"` 일 때 뽑힐 비율. 0 이면 안 뽑힘 |
| `chance` | 효과/묶음 항목 | `pick: "all"` 일 때 그 항목이 실행될 확률 (%) |
| `chance` | 규칙 | 규칙 자체가 실행될 확률 (%). 꽝이면 아무 일도 없다 (아래 금액 규칙으로 넘어가지 않음) |
| `count` | 규칙/묶음 | `pick: "random"` 일 때 중복 없이 몇 개 뽑을지 (기본 1) |
| `pick` | 묶음 | 묶음 안에서도 `all` / `random` 을 쓸 수 있다 (기본 `all`). 묶음 안에 묶음도 가능 |

- 효과 항목의 `count` 는 효과 파라미터다 (예: `untidy` 의 꺼낼 개수). 뽑을 개수 `count` 는 규칙이나 묶음에만 적는다.
- 무엇이 몇 % 로 뽑혔는지 게임 로그(`BepInEx/LogOutput.log`)에 `[확률]` 로 남는다.
- 기본 설정의 30,000~49,999 규칙이 예시다 (90% 대량 꺼내기 / 10% 전부 섞기).

### effects — 효과별 기본값

`"effects": { "<id>": { ... } }` 에 적은 값이 그 효과의 기본값이 된다. 우선순위는
**모드 내장 기본값 < `effects` 표 < 규칙 안에 적은 값**.

모든 효과 공통 키:

| 키 | 설명 |
| --- | --- |
| `enabled` | `false` 면 그 효과는 어디서 불려도 실행되지 않는다 |
| `label` | 알림과 화면 왼쪽 아래에 표시되는 이름 |
| `target` | (각자 효과만) `all`: 모드 설치한 전원 / `self`: 후원 받은 사람만 / `random`: 한 명 랜덤 |
| `duration` | (지속 효과만) 지속 시간(초). 진행 중에 같은 효과가 또 오면 시간이 더해진다 |
| `scope` | 참고용 표시 (`local` / `world`). 바꿔도 동작은 달라지지 않는다 |

### test — 테스트 실행

`nonce` 숫자를 바꾸면 게임이 한 번 실행한다 (솔로 또는 호스트의 게임에서만 실행). 설치기의 테스트 버튼이 이 값을 올려 저장한다.

```json
"test": { "nonce": 5, "effect": "untidy", "count": 30 }
"test": { "nonce": 6, "effect": "", "amount": 5000, "user": "테스트", "text": "후원 메시지" }
```

- `effect` 가 있으면 그 효과 하나를 실행한다. 같은 객체에 적은 다른 키(`count` 등)는 효과 파라미터로 쓰인다.
- `effect` 가 비어 있으면 `amount` 금액의 후원이 온 것처럼 규칙을 거쳐 실행한다.

## 효과 목록

### 지속 효과 — 각자 화면/조작 (`target` 사용 가능)

| id | 이름 | 파라미터 (기본값) | 설명 |
| --- | --- | --- | --- |
| `invert_move` | 이동 반전 | `duration` 15 | 앞뒤좌우 이동이 반대로 |
| `invert_look` | 시점 반전 | `duration` 15 | 마우스 시점이 반대로 |
| `slow` | 느려짐 | `duration` 15, `mult` 0.35 | 이동 속도 배율 (0.05~1) |
| `fast` | 폭주 | `duration` 15, `mult` 2.8 | 이동 속도 배율 (1~8) |
| `low_gravity` | 저중력 | `duration` 20, `gravityMult` 0.2, `jumpMult` 2.5 | 중력/점프 높이 배율 |
| `jumpy` | 강제 점프 | `duration` 12, `interval` 0.7 | `interval` 초마다 저절로 점프 |
| `no_jump` | 점프 금지 | `duration` 20 | |
| `freeze` | 얼음 | `duration` 5 | 이동/점프 불가 (시점은 움직임) |
| `spin` | 빙글빙글 | `duration` 6, `speed` 300 | 초당 `speed` 도로 시점이 회전 |
| `drunk` | 만취 | `duration` 15, `strength` 1 | 시점이 흔들리고 화면이 기울어짐 |
| `shake` | 화면 흔들림 | `duration` 6, `strength` 0.9 | 세기 0~1. 게임 옵션의 Head Bob 을 끄면 약해진다 |
| `fisheye` | 어안 렌즈 | `duration` 15, `fov` 140 | 시야각 |
| `zoom` | 망원경 | `duration` 15, `fov` 18 | 시야각 |
| `flip` | 화면 뒤집기 | `duration` 12, `angle` 180 | 화면 회전 각도 |
| `sensitivity` | 감도 폭주 | `duration` 15, `mult` 6 | 마우스 감도 배율 (1 보다 작으면 둔해짐) |
| `tiny` | 꼬마 | `duration` 20, `height` 0.7 | 키(m). 원래 약 1.85 |
| `one_hand` | 한 손 | `duration` 30, `capacity` 1 | 들 수 있는 개수 제한 |
| `darkness` | 암전 | `duration` 8, `alpha` 0.93 | 화면을 검게 덮는 정도 0~1 |
| `tunnel` | 터널 시야 | `duration` 15, `size` 0.35 | 가운데만 보임. `size` 가 작을수록 좁다 |
| `sound_spam` | 소음 | `duration` 8, `interval` 0.2, `volume` 1 | 효과음을 무작위로 계속 재생 |
| `hide_hud` | HUD 숨김 | `duration` 20 | 정리 수치/손/재화 표시 숨김 |
| `timescale` | 시간 왜곡 (실험적) | `duration` 8, `scale` 0.4 | 게임 속도. 멀티에서는 어긋날 수 있음 |

### 즉발 효과 — 각자 (`target` 사용 가능)

| id | 이름 | 파라미터 (기본값) | 설명 |
| --- | --- | --- | --- |
| `snow_screen` | 눈 범벅 | `count` 3, `interval` 0.5 | 화면에 눈이 묻는다 |
| `snowballs` | 눈덩이 세례 | `count` 10, `interval` 0.25, `distance` 2.5 | 눈덩이가 날아와 맞는다 |
| `drop_all` | 전부 떨어뜨리기 | | 손에 든 물건을 모두 떨어뜨림 |
| `throw_all` | 전부 던지기 | `interval` 0.2, `charge` 1 | 손에 든 물건을 차례로 던짐 |
| `teleport_start` | 시작 지점으로 | | 레벨 시작 위치로 순간이동 |
| `confetti` | 색종이 | `seconds` 6, `density` 1 | 연출용 |
| `indoor_snow` | 실내 눈 | | 연출용. 스노우글로브가 있는 레벨에서만 |
| `skill` | 스킬 발동 | `skill` "Insight" | `Insight` `Summon` `Guide` `AutoPlace` `Chimney` `ElfGlasses`. 게임의 사용 조건(보유, 손에 든 물건 등)을 그대로 따른다 |
| `auto_place` | 손에 든 것 자동 정리 | | 도움 효과 |

### 월드 효과 — 호스트(또는 솔로)가 한 번 실행, 전원에게 보임

| id | 이름 | 파라미터 (기본값) | 설명 |
| --- | --- | --- | --- |
| `reshuffle` | 전부 다시 섞기 | `force` false | 바닥의 물건을 전부 다시 흩뿌림 (게임의 "다시 섞기") |
| `scatter_misplaced` | 잘못 놓인 것 흩뿌리기 | `force` false | 틀린 칸에 놓인 물건만 꺼내 흩뿌림 |
| `untidy` | 정리한 물건 꺼내기 | `count` 15, `force` false | 선반에 넣은 물건 `count` 개를 무작위로 꺼내 흩뿌림 |
| `tidy_help` | 정리 도우미 | `count` 10 | 가까운 바닥 물건 `count` 개를 제자리에 넣어 줌 (도움 효과) |
| `item_quake` | 물건 들썩 (실험적) | `radius` 6, `strength` 3, `max` 60 | 플레이어 주변 바닥 물건을 튕겨 올림 |
| `money` | 돈 변경 | `amount` -50 | 재화 증감. 0 아래로는 내려가지 않음 |
| `cat_help` | 고양이 호출 | | 고양이가 있을 때만 |

- 게임은 한 번에 한 번씩만 섞을 수 있다. 섞거나 꺼내는 중에 다른 월드 효과(`money` 제외)가 오면 버리지 않고 기다렸다가,
  물건이 다 가라앉은 뒤 온 순서대로 실행한다. 기다리는 효과는 화면 오른쪽 위 돈 표시 아래의 "대기열" 목록에 순서대로 보인다
  (`queue.maxHoldSeconds` 초 넘게 막혀 있으면 버림). 알림에는 "(대기중)"이 붙고, 실제로 실행될 때 "(대기 실행)" 알림이 한 번 더 뜬다.
- 후원으로 시작된 섞기는 게임 메뉴의 "다시 섞기"보다 덩어리 사이 기다림을 줄여 더 빨리 끝난다.
- 튜토리얼 중에는 게임이 섞기를 막기 때문에 `reshuffle` `scatter_misplaced` `untidy` 도 건너뛴다. `"force": true` 를 주면 무시하고 실행한다.
- 월드 효과로 바뀐 물건 위치는 실제 세이브에 남는다.

## 빌드

.NET 8 SDK 필요.

```
dotnet build mod/ChzzkChaos/ChzzkChaos.csproj -c Release     # 모드. 게임에 BepInEx 가 있으면 plugins 폴더로 복사됨
dotnet build installer/Installer.csproj -c Release           # 설치기 → installer/bin/Release/ChzzkChaosInstaller.exe
```

- 게임 설치 경로가 다르면 `-p:GameDir="..."` 로 지정. 게임 폴더로 복사하지 않으려면 `-p:NoDeploy=true`.
- 설치기는 방금 빌드한 모드 dll, `installer/assets/BepInEx_win_x64.zip` (BepInEx 5.4.23.6, LGPL-2.1), `shared/*.json`,
  Newtonsoft.Json 을 exe 안에 넣는다. 모드를 고쳤으면 모드 → 설치기 순서로 다시 빌드한다.
- 효과를 추가하면 `shared/effects.json` 에 항목을 넣고 `Effects.cs` 에 동작을 구현한다. 설치기 화면에는 자동으로 나온다.
- 설치기 명령줄 모드:
  `--status [폴더]`, `--install [폴더] [--channel 주소]`, `--uninstall [폴더] [--keep-loader] [--keep-config]`,
  `--check-channel 주소`, `--export [폴더] 파일` (공유 코드도 출력), `--import [폴더] 파일또는코드`.
  개발용: `-selftest 가짜게임폴더` (편집 로직 점검), `-snapshot 출력폴더 [게임폴더]` (화면을 PNG 로 저장).

## 확인된 것 / 아직 안 된 것

- 솔로에서 모든 효과 실행, 설정 실시간 반영까지 확인 (이전 버전, 게임 안).
- 치지직 연결: 모드의 연결 코드(`Chzzk.cs`)를 게임 밖에서 그대로 돌려 방송 중인 채널 4곳에 붙었고, 5분 동안 실제 후원 11건(익명 포함)을 받음.
- 설치기: 채널 확인(방송 중 채널·없는 채널·잘못된 주소), 설치·채널 저장·내보내기·불러오기·삭제(가짜 게임 폴더), 편집 로직 자체 점검 23개 통과.
- 아직 못 한 것: 실제 멀티플레이 확인(효과 전달, 게스트 화면의 대기열, 파티 후원 중복 방지), 실제 파티 후원 수신 확인.
