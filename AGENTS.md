# dorfromantik-hint — правила для AI-агентов

## Что это

BepInEx 5 (Mono) плагин `DorfromantikHint` (GUID `hermes.dorfromantik.hint`) для Dorfromantik.
**Только внутриигровой оверлей, без веба/сервиса/файлов** (в отличие от архивного `../dorfromantik-bridge-archive-v1.3.zip`):

1. **Снизу слева** — цифра = максимум контактных рёбер, которые текущая плитка может дать
   (max по всем допустимым клеткам/поворотам границы поля: строгое правило рёбер ∩ маска TileFitter).
2. **Подсветка топ-9** — цифры **1..9** в топ-9 клетках (разные координаты, на клетку лучший поворот):
   переключается нажатием кнопки мыши «Назад» (`Markers.MouseButton = 3`, X1) или клавишей **G**;
   удержание **H** показывает их, пока клавиша зажата (старое поведение).
3. **J** — переключатель полного отключения расчёта (при выключении оверлей скрыт и CPU не тратится).
4. **Клавиши 1..9** (digit/numpad) — перемещают камеру к клетке с этим маркером
   (`CameraMovement.MoveCameraTowardsPrecisePosition(target, 0.6f)`, цель — `GridToWorldPos(top[i])`).
5. **Z** (клавиша) / **передняя боковая кнопка мыши (X2)** — временный прогноз для клетки под курсором:
   цифра **снизу справа** = через сколько плиток из очереди придёт плитка, подходящая в эту клетку
   (0 = текущая подходит; лимит `LIMIT_Z = 5000`, при превышении — `5k+`). Подходит = все контактирующие
   рёбра строго совпадают (`EdgeMatchMask`) И `TileFitter`-ограничения (constraining non-hybrid) разрешают
   поворот. Результат временный: при сдвиге плитки на другую клетку цифра сбрасывается. **Снизу слева**
   (над цифрой макс. контактов) рисуется сама подходящая плитка — шестигранник с покрашенными секторами
   рёбер (цвета `EdgeColors` по GroupTypeId: 0 village, 1 forest, 2 agriculture, 3 tracks, 4 water,
   5 meadow) и её номером; повторное **Z** по той же клетке показывает следующую подходящую плитку
   (ленивый скан `ZAdvanceScan` 0..2 → симуляция 3..5000, в конце цикл заворачивается на первую).
   Если включён
   показ V, дополнительно на время наведения считаются открытые соседи клетки (лимит `LIMIT_NEIGH = 2000`,
   `2k+`) в имитации «текущая плитка уже поставлена в клетку под курсором»: счёт с 1 для следующей плитки,
   направление к соседу переопределяется гранью текущей плитки (`WithHoverPlaced`); хранится отдельно в
   `zTempPredict` и не портит постоянные значения V.
6. **V** — переключатель всего оверлея: при включении считает все открытые клетки (лимит `LIMIT_ALL = 100`,
   `100+`) и показывает числа + топ-9 маркеры; повторное нажатие всё скрывает и очищает (`vMode=false`).
   Без V соседи по Z не считаются и карта не рисуется. Постоянные значения появляются от:
   - включения V — все открытые клетки, уже известные значения >100 или over-limit не пересчитываются;
   - постановки плитки при включённом V — соседние клетки и клетки со счётчиком 0 (нужная плитка ушла
     в другое место) пересчитываются с лимитом `LIMIT_PLACE = 100`, остальным положительным −1;
     клетка с поставленной плиткой удаляется;
   - отката (undo, счётчик поля −1) — пересчет открытых клеток вокруг убранной плитки (лимит 100);
   - поворота плитки — пересчет клеток со счётчиком 0; сброса/замены плитки — положительным −1, нулевым пересчет.
   Числа рисуются мелким (0.7 от `Markers.FontSize`) полупрозрачным цветом (alpha 0.40) по дальности:
   ≤20 зелёный, ≤50 жёлтый, ≤100 оранжевый, >100 и `100+/2k+/5k+` красный. Маркеры 1..9 рисуются
   выше центра на `mfs*0.55` px, числа V ниже. Список подходящих плиток (`LIST_MIN_VALUE = 0`) пишется
   для всех клеток, до `EXTRA_MAX = 4` номеров через запятую (скан `EXTRA_LIMIT = 2000` плиток дальше
   лимита); хранится в `vExtra` / `zTempExtra`. Числа висят до установки плитки на клетку или пока
   не станут меньше 0 (over-limit коды отрицательные, показываются как `5k+/2k+/100+`).
7. Генерация предсказаний — быстрый симулятор без инстанса плиток (`FastTile`: any/cnh маски рёбер на
   направление; `GenerateNormalFast` повторяет `TileGenerator.GenerateTile` включая порядок `Random`
   вызовов; квесты через `GetRandomQuestTile` + `GetQuestFast` из префаба). `Debug.VerifySim` сравнивает
   маски с реальным `GenerateTile` на 30 шагах (проверено: 0 расхождений). Счётчики генератора не
   меняются, `Random.state` сохраняется/восстанавливается.

## Камера / зум

- Ванильный лимит отдаления — `SettingsRouter.MaxZoomOutDistance = -18` (int, клампится в
  `CameraZoom.Zoom`; `defaultSettings.maxZoomOutDistance = -18`). Плагин раз в 0.5 с в `Update`
  принудительно выставляет `RoundToInt(-18 × Camera.ZoomOutMultiplier)` (по умолчанию −72, т.к.
  `UpdateSettings` из меню настроек может сбросить значение обратно).
- Доступ к роутеру: `OverwritingSingleton<IngameUi>.Instance.settingsRouter` (public поле),
  `SettingsRouter.SetMaxZoomOutDistance(int)` — public.
- `CameraMovement` — глобальный класс (как `CameraController`/`CameraZoom`), метод
  `MoveCameraTowardsPrecisePosition` использует DOTween и сам зовёт `uiScalingManager`/`OnCameraMoved`.

## Как считается (совпадает с архивной страницей v1.3)

- Рёбра — 6-битные маски групп 0..4; пустое ребро → луг (бит 5). Контакт: точное равенство;
  гибрид/вокзал `[4,3]` совпадает с лу́гом и по общей группе; вода↔луг — «луг/вода».
- Кандидат валиден, если ВСЕ контактирующие рёбра совпадают И `TileFitter.TileFitsInSlotAtRotation`
  (маска из `TileSlotPreviewer.AllTileSlots`) разрешает этот поворот в этой клетке.
- Очки (v1.4), база за контакт: **река** (водная грань соседа без `LakeShore`) 6, ж/д 8,
  **озеро** (водная грань соседа-плитки с компонентом `Dorfromantik.LakeShore`; это и есть
  «луг/вода») 1, луг/вода 1, луг 1, лес/деревня/поля 1.5; грань вокзала `[4,3]`: закрыта ж/д → 6,
  водой → 5, лу́гом → 1.5 (вокзал-вокзал → 6). Функция `ContactBase(handEdge, mapEdge, mapIsLake, ...)`
  в C#; флаг озера — `IsLakeTile(Tile)` = `GetComponentsInChildren<LakeShore>(true).Length > 0`
  (кеш `lakeCache` по instance id, сбрасывается при Clear). Счётчик `water`/`rail` для тай-брейка —
  по флагам из `ContactBase`; × множитель по числу контактов `CloseMult = [_,1,1.1,1.2,1.65,4,12]`
  (n=1..6). Сортировка: score↓, (вода+жд)↓, neigh↓, y↑, x↑, rot↑; дубликаты клеток отбрасываются
  (лучший поворот остаётся).
- `maxContacts` = максимум `neigh` среди всех валидных кандидатов (0..6).

## Пересчёт и производительность

- `Update()` каждый кадр опрашивает клавиши (Z/V, цифры 1..9) и кнопки мыши (X1 — цикл маркеров,
  X2 — Z) и раз в 0.1 с тикает `Tick()`.
- Расчёт только по событию: сигнатура `(cur instanceID, cur.RotationIndex, world.TotalTileCount)`
  меняется, когда поставлена старая плитка и в руке появилась новая. Периодического страховочного
  пересчёта по таймеру НЕТ. Повтор допускается не чаще 1 раза в секунду и только если расчёт не
  состоялся (нет мира/слотов/пустого поля) — при «0 кандидатов» `hasData = true`, чтобы не крутить цикл.
- При смене только поворота (тот же `curId` и `TotalTileCount`) переиспользуются кеши
  `cachedBoard` / `cachedFrontier` / `cachedSlotMasks`; `TileFitter.TileFitsInSlotAtRotation`
  (6×slots, ~1000 вызовов) не вызывается. Кеши сбрасываются в `Clear()`.
- Маски рёбер плиток поля кешируются по instance id (с проверкой rotation).
- `calcDisabled` (клавиши J больше нет, флаг всегда false) — оставлен только как guard в `Update`.
- В главном меню (`FindObjectsOfType<MainMenuScreen>()` только если есть `CurrentTile`) скрыто.

## Отрисовка

- `OnGUI`: проекция центра клетки `GridCalculator.GridToWorldPos(new Vector2Int(x,y))` →
  `cam.WorldToScreenPoint` → `Screen.height - sp.y`; пропуск при z<=0 и за пределами экрана.
- Z-прогноз активируется клавишей Z; V-режим — клавишей V и передней боковой кнопкой мыши
  (`Mouse.current.forwardButton`, фолбэк `Input.GetMouseButtonDown(4)`); кнопка «Назад» (X1) по-прежнему переключает метки.
- Кнопка мыши и клавиши: `UnityEngine.InputSystem.Mouse.current` / `Keyboard.current`
  (`wasPressedThisFrame` для переключателей, `isPressed` для H), фолбэк — `Input.GetMouseButtonDown(n)`,
  `Input.GetKeyDown(KeyCode.G/J/Z/V)`, `Input.GetKey(KeyCode.H)` (в try/catch).
- Надписей в оверлее нет — только цифры (подпись «макс. контактов» удалена в v1.5).
- Цвета цифр: слева снизу жёлтая, справа снизу (Z-прогноз) бирюзовая `(0.37,0.88,1)`.
- Палитра рангов `RankColors` (1 жёлтый, 2 бирюзовый, ...), тень чёрным под цифрой.
- Конфиг BepInEx (`BepInEx/config/hermes.dorfromantik.hint.cfg`): `Hint.ShowMaxContacts` (true),
  `Hint.ShowTop1Always` (false), `Hint.FontSize` (34), `Markers.FontSize` (26),
  `Markers.MouseButton` (3). `Compute.RefreshSeconds` удалён в v1.1.

## Сборка

`bash build.sh` — csc .NET Framework (C# 5, `/noconfig`) → `bin/DorfromantikHint.dll` и копия в
`BepInEx/plugins/DorfromantikHint/`. При запущенной игре копирование падает (Permission denied):
`taskkill /IM Dorfromantik.exe`, пауза ~8 с, копирование, запуск `cmd /c start "" "Dorfromantik.exe"`
(игра при этом стартует на главном меню — прогресс не теряется, он сохраняется при закрытии).

## Установщик (один файл)

`bash build-installer.sh` собирает плагин, пакует BepInEx-бандл из локальной игры во временный zip
(`src/make_bundle.py`: `BepInEx/core`, `BepInEx/config/BepInEx.cfg`, `doorstop_config.ini`, `winhttp.dll`,
`unstripped_corlib` — нужен из-за stripped Mono в игре; zip удаляется после сборки) и компилирует
`bin/DorfromantikHintSetup.exe` (`src/Installer.cs`, `/target:winexe`, оба файла встроены ресурсами
`bepinex_bundle.zip` и `PluginDll`). Отдельной папки/копии бандла в проекте нет. Запуск из любой папки
двойным кликом: ищет игру в Steam (реестр HKCU/HKLM → `libraryfolders.vdf`), рядом с exe или спрашивает
папку с `Dorfromantik.exe`; если BepInEx уже есть — пишет только плагин, иначе разворачивает бандл
(существующие файлы не перезаписывает), затем пишет `BepInEx/plugins/DorfromantikHint/DorfromantikHint.dll`.
Проверка без диалогов: `DorfromantikHintSetup.exe --dir <папка> --silent`. Если игра запущена — отказывается ставить (код 2).

## Грабли компилятора C# 5 (csc /noconfig)

- `HashSet<T>` требует `/r:System.Core.dll`; `Unity.InputSystem.dll` подключать явно (не попадает в glob
  `UnityEngine*.dll`); `Camera.allCameras` недоступен → `FindObjectsOfType<Camera>()`; у `GUIStyle.fontSize`
  нет геттера → хранить размер в отдельном поле; `GUI.Label` только с `GUIContent`.
- В stripped UnityEngine игры нет `GUI.DrawTexture`/`GUI.DrawTextureWithTexCoords` и `Mathf.Rad2Deg`:
  текстуру рисуем через `GUI.Label(rect, new GUIContent("", tex, ""), style)` (картинка native-размера),
  градусы считаем как `* 57.29578f`. `Mathf.Atan2`, `Texture2D.SetPixels`, `TextureFormat.ARGB32` есть.
- `Input.GetMouseButton` может кидать исключение, если активен только новый Input System → сначала
  смотрим `UnityEngine.InputSystem.Mouse.current`, затем фолбэк в try/catch.

## Архив

Старый плагин с вебом (`hermes.dorfromantik.bridge`: HTTP :8765, `state.json`, страница `map.html`)
сохранён как `C:\Users\sanya\dev\dorfromantik-bridge-archive-v1.3.zip` (исходники, build.sh, bin, tools,
out). В игре его DLL убран из `BepInEx/plugins` (перенесён в `BepInEx/plugins_old_bridge`), чтобы не
конфликтовал с новым.
