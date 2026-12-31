<img width="1595" height="852" alt="image" src="https://github.com/user-attachments/assets/a4fae624-ead2-404a-9081-2932aa0ded35" />



# Dorfromantik Hint (BepInEx 5, Mono)

In-game advisor plugin for Dorfromantik.

## Controls

- **V** — toggle the whole overlay on/off: map numbers and top-9 markers (digits **1..9**).
  On enable all open cells are computed (limit 100, beyond that `100+`); when a tile is placed, its
  neighbouring cells and zero-counter cells are recomputed while other positive counters are
  decremented; on undo the cells around the removed tile are recomputed. On rotation change only
  zero-counter cells are recomputed.
- **Mouse back button (X1)** — jump to the next top-9 place (1, 2, 3 … 9, then wrap to 1).
  After a tile is placed the cycle starts again from 1.
- **1..9** (top row or numpad) — move the camera to the cell with that number.
- **Z** (or **mouse forward button, X2**) — temporary forecast for the hovered cell: bottom-right
  shows how many tiles from the queue until a fitting tile arrives (0 = current tile fits; limit
  5000, beyond that `5k+`), bottom-left shows a hexagon of that fitting tile with painted edges and
  its number. Pressing Z again on the same cell shows the next fitting tile. Moving the cursor
  discards the result.
- **Bottom-left** — number: maximum contact edges the tile in hand can give.
- Camera zoom-out limit is increased 4× (vanilla −18 → −72).

## What is shown

- **Map numbers (V mode)** — small semi-transparent digits, colour by distance: ≤20 green, ≤50
  yellow, ≤100 orange, more and `100+`/`2k+`/`5k+` red. For every cell, instead of a single number
  up to 4 fitting tiles are listed comma-separated (queue positions; each number is coloured
  separately).
- **Top-9 markers** — chosen only among cells where the tile in hand fits perfectly (all contacting
  edges match and TileFitter allows the rotation). Ranked by the last (largest) number of the
  fitting-tile list, descending: e.g. `11,50,70,110` ranks above `4,5,30,60`.
- **V + Z** — while hovering with Z, open neighbours of the cell (limit 2000, `2k+`) are also
  shown temporarily, assuming the current tile is already placed on the hovered cell.

## Build and install

**Users:** run `DorfromantikHintSetup.exe` from any folder — it finds Dorfromantik via Steam (or asks
for the folder), installs BepInEx if needed and puts the plugin into `BepInEx/plugins/DorfromantikHint/`.

**Developers:**

- `bash build.sh` — compile → `bin/DorfromantikHint.dll` and copy into the game;
- `bash build-installer.sh` — build the plugin + pack the BepInEx bundle → `bin/DorfromantikHintSetup.exe`.

## Settings (`BepInEx/config/hermes.dorfromantik.hint.cfg`)

| Key | Default | Meaning |
|---|---|---|
| `Hint.ShowMaxContacts` | `true` | bottom-left "max contacts" digit |
| `Hint.ShowTop1Always` | `false` | always draw cell #1 |
| `Hint.FontSize` | `34` | bottom-left digit font size |
| `Markers.FontSize` | `26` | map digits 1..9 font size |
| `Camera.ZoomOutMultiplier` | `4` | zoom-out multiplier (1 = vanilla) |
| `Debug.LogTop` | `false` | log candidates to the BepInEx log |
| `Debug.VerifySim` | `false` | verify the prediction simulator against the real generator |

---

# Dorfromantik Hint (BepInEx 5, Mono)

Внутриигровой плагин-советник для Dorfromantik.

## Управление

- **V** — включить/выключить оверлей целиком: числа на карте и маркеры топ-9 (цифры **1..9**).
  При включении считаются все открытые клетки (лимит 100, дальше `100+`); при постановке плитки
  соседние клетки и клетки со счётчиком 0 пересчитываются, остальным положительным −1; при откате
  пересчитываются клетки вокруг убранной плитки. При смене только поворота пересчитываются клетки
  со счётчиком 0.
- **Кнопка мыши «Назад» (X1)** — перейти к следующему месту из топ-9 (1, 2, 3 … 9, затем снова 1).
  После установки плитки счёт начинается заново с 1.
- **1..9** (верхний ряд или numpad) — переместить камеру к клетке с этим номером.
- **Z** (или **передняя боковая кнопка мыши, X2**) — временный прогноз для клетки под курсором: справа
  снизу через сколько плиток из очереди придёт подходящая (0 = текущая подходит; лимит 5000, дальше
  `5k+`), снизу слева — шестигранник подходящей плитки с покрашенными гранями и её номером. Повторное
  Z по той же клетке показывает следующую подходящую плитку. При сдвиге курсора результат исчезает.
- **Снизу слева** — число: максимум контактных рёбер, которые плитка в руке может дать.
- Лимит отдаления камеры увеличен в 4 раза (ванильный −18 → −72).

## Что показывает

- **Числа на карте (режим V)** — мелкие полупрозрачные, цвет по дальности: ≤20 зелёный, ≤50 жёлтый,
  ≤100 оранжевый, больше и `100+`/`2k+`/`5k+` — красный. Для каждой клетки вместо одного числа
  пишутся до 4 подходящих плиток через запятую (номера в очереди; цвет каждого числа считается
  отдельно).
- **Маркеры топ-9** — только среди клеток, куда плитка в руке идеально встаёт (все контактирующие
  рёбра совпадают и TileFitter разрешает поворот). Рейтинг — по последнему (самому большому) числу
  списка подходящих плиток по убыванию, например `11,50,70,110` выше, чем `4,5,30,60`.
- **Режим V + Z** — при наведении с Z дополнительно временно показываются открытые соседи клетки
  (лимит 2000, `2k+`) в предположении, что текущая плитка уже поставлена в клетку под курсором.

## Сборка и установка

**Пользователю:** запустить `DorfromantikHintSetup.exe` из любой папки — он найдёт Dorfromantik через
Steam (или спросит папку), при необходимости поставит BepInEx и положит плагин в
`BepInEx/plugins/DorfromantikHint/`.

**Разработчику:**

- `bash build.sh` — компиляция → `bin/DorfromantikHint.dll` и копия в игру;
- `bash build-installer.sh` — сборка плагина + упаковка BepInEx-бандла → `bin/DorfromantikHintSetup.exe`.

## Настройки (`BepInEx/config/hermes.dorfromantik.hint.cfg`)

| Ключ | По умолчанию | Смысл |
|---|---|---|
| `Hint.ShowMaxContacts` | `true` | цифра «макс. контактов» снизу слева |
| `Hint.ShowTop1Always` | `false` | всегда рисовать клетку #1 |
| `Hint.FontSize` | `34` | размер цифры снизу слева |
| `Markers.FontSize` | `26` | размер цифр 1..9 на карте |
| `Camera.ZoomOutMultiplier` | `4` | во сколько раз дальше можно отдалить камеру (1 = как в игре) |
| `Debug.LogTop` | `false` | писать кандидатов в лог BepInEx |
| `Debug.VerifySim` | `false` | сверять симулятор предсказаний с реальным генератором |
