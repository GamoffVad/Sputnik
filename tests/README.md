# Тесты Спутника: обзор

Ниже перечислены все проверки репозитория. Время указано приблизительно (полная сборка уже выполнена). Колонка «Рабочий стол» означает, что проверка открывает настоящие WPF-окна и требует интерактивного сеанса Windows (на раннере GitHub `windows-2025` он есть). Подробные описания и команды запуска — в разделах ниже.

| Проверка | Что покрывает | Время | Рабочий стол | CI |
|---|---|---|---|---|
| `Sputnik.UnitTests` (xUnit) | Сервисы, профили, питомцы, заметки, синхронизация папок, векторы форматов | до 1 мин | нет | `windows-ci.yml` / `build-and-test` |
| `Sputnik.UnitTests/FormatVectorsTests.cs` | Общие векторы `tests/vectors`: манифест `.pet` и модель блоков заметки | секунды | нет | там же |
| `macos/tests/check_vectors.py` | Те же векторы: форма файлов и эталонная модель правил `.pet` на Python (клиент macOS) | секунды | нет | `windows-ci.yml` / `format-vectors` (ubuntu) |
| `workspace-check --components` | Страницы, избранное, напоминания, заметки, ответы API, импорт питомцев, горячие клавиши | 2–4 мин | да | `ui-checks` |
| `workspace-check` (режимы `--appearance-only`, `--notes-only`, `--sphere-preview-only`, `--glass-icons-only`, `--clipping-only`, `--note-paste-only`, `--note-menu-only`, без аргументов) | Размеры окон, автоцвет, настройки, меню, сфера, анимации | 3–6 мин | да | только локально (`Run-Checks.ps1`) |
| `pet-removal-check` | Удаление и возврат питомца, защита встроенного | до 1 мин | да | `ui-checks`, релиз |
| `notification-check` | Окно напоминания, отложить/выполнить, связанная заметка | 1–2 мин | да | `ui-checks`, релиз |
| `memory-check` | Кадры атласа, кэш, освобождение предпросмотра | 1–2 мин | да | `ui-checks`, релиз |
| `application-icons-check` | Значки EXE/DOCX/ярлыков, избранное, сфера | 1–2 мин | да | `ui-checks`, релиз |
| `favorites-notes-check` | Значки сайтов, избранное, линейки и шрифты заметок | 2–3 мин | да | `ui-checks`, релиз |
| `note-snapping-check` | Привязка и стыковка заметок, `WM_MOVING` | до 1 мин | да | `ui-checks`, релиз |
| `fixed-area-check` | Общая опора, размеры и положение питомцев | 1 мин после загрузки | да | `ui-checks` |
| `neutral-pose-check` | Пакет v3, пиксельное сравнение опорного кадра, переходы | 1–2 мин | да | `ui-checks` |
| `playback-controls-check` | Кнопки воспроизведения питомца | до 1 мин | да | только релиз (нужен payload) |
| `tray-check` | Значок и меню в трее | до 1 мин | да | только локально |
| `eagle-check`, `beat-package-check` | Реальные пакеты питомцев из релиза | 1–2 мин | да | только релиз (скачивают пакеты, нужен payload) |
| `installed-library-check` | Установленная библиотека питомцев пользователя | до 1 мин | да | нет (читает данные установленного приложения, запускать вручную) |
| `legacy-smoke` | Сборка .NET Framework 4.8 (Windows 7), x64/x86 | 2–3 мин | да | сборка net48 в CI, запуск — `Run-Checks.ps1 -Legacy` |
| `model-picker-check.mjs`, `picker-popover-check.mjs`, `pet-theme-check.mjs` | Скрипты веб-интерфейса (Node.js) | секунды | нет | нет (запуск вручную) |

`Run-Checks.ps1` последовательно запускает все WPF-проверки локально; `-Legacy` добавляет Windows 7.

## Векторы форматов

`tests/vectors/` содержит независимые от языка JSON-файлы, общие для Windows (WPF) и macOS (Swift):

- `pet-manifest.json` — проверка манифеста `.pet` (допустимые и недопустимые случаи: обход пути, геометрия, размеры, повторы и зарезервированные идентификаторы). Формат описан в `SPEC.md`, эталон — `Pets/PetPackages.cs`.
- `note-content.json` — круговое преобразование модели блоков заметки (`BlockData` / `InlineData` в `Notes/StickyNoteContent.cs`).
- `generate.py` — генератор обоих файлов: `python tests/vectors/generate.py tests/vectors`. Правьте генератор, а не JSON вручную.

Windows проверяет векторы в `FormatVectorsTests.cs` (`dotnet test tests/Sputnik.UnitTests/Sputnik.UnitTests.csproj -c Release --filter FormatVectorsTests`). Для macOS `python3 macos/tests/check_vectors.py` проверяет форму файлов и согласованность эталонной модели правил; подключение векторов к самому Swift-клиенту пока не сделано. Новое правило формата добавляйте векторами в обе реализации.

## Запуск в CI

`.github/workflows/windows-ci.yml` запускается при изменениях в `tests/**` и исходниках: `build-and-test` (сборка, unit-тесты, сборки Windows 7), `ui-checks` (проверки WPF без установочного payload; все проверки выполняются даже после сбоя, итоговый шаг перечисляет упавшие, журналы `artifacts/qa` сохраняются при ошибке) и `format-vectors`. Тяжёлые проверки с payload и пакетами питомцев остаются в `windows-release.yml`.

# Проверка Windows-интерфейса

Запускать из корня репозитория в интерактивном сеансе Windows с .NET SDK 10. Тесты открывают настоящие WPF-окна. Во время прогона не взаимодействуйте с ними. Тестовые заметки, настройки и изображения создаются в `artifacts`; пользовательские данные не заменяются. API использует подменённый HttpMessageHandler, значки сайтов — временный HTTP-сервер на loopback. Отправки сообщений во внешние сервисы нет.

Общий запуск с журналом: `./tests/Run-Checks.ps1`. Добавьте `-Legacy` для проверки .NET Framework x64/x86. Отдельные команды приведены ниже.

`favorites-notes-check` проверяет загрузку PNG и SVG (включая локальную Vite-страницу с `/vite.svg`, градиентами и data URI), восстановление повреждённого кэша, резервный favicon при медленной странице, обновление карточки без повторного открытия, сохранение значка при редактировании и защиту от запоздалого ответа после удаления. Проверяет компактность карточек, кнопки удаления, события DragOver/Drop и сохранение порядка. В заметках сравнивает реальные координаты базовых линий GlyphRun для размеров 11/13/18/22/28 и пиксели тетрадных линий до и после изменения шрифта выделения и всей заметки. Проверяет отсутствие обрезки, отмену размера, RTF, полужирный текст, код, сохранение/открытие и возврат обычных метрик при отключении разлиновки, включая абзац после Enter. Команда: `dotnet run --project tests/favorites-notes-check/Check.csproj -c Release -- artifacts/favorites-notes-check/current`. Для .NET Framework добавьте `-p:Win7=true -p:PlatformTarget=x64 -p:SputnikDirectory=<каталог сборки>`; x86 проверяется отдельно. Пользовательские данные и ассоциации файлов не меняются.

`note-snapping-check` проверяет привязку краёв и центров заметок, четыре направления стыковки, ближайшего соседа, масштаб экрана 100–200%, отрицательные координаты мониторов, реальный обработчик `WM_MOVING`, исключение скрытых окон и сохранение позиции после открытия. Команда: `dotnet run --project tests/note-snapping-check/Check.csproj -c Release -- artifacts/note-snapping-check/<новая-папка>`. Пользовательские заметки не используются.

`notification-check` проверяет компактное окно рядом с питомцем и открытым меню, длинный текст, видимость кнопок, отложенное и выполненное напоминание, закрытие без выполнения, связанную заметку, ошибку сохранения и номер версии в меню. Команда: `dotnet run --project tests/notification-check/Check.csproj -c Release -- artifacts/notification-check/current`. Для сборки Windows 7 добавьте `-p:Win7=true -p:PlatformTarget=x64 -p:SputnikDirectory=<каталог net48>`; x86 проверяется отдельно. Вторым аргументом после каталога отчёта можно передать пакет ёлки: он будет установлен только в тестовую библиотеку.

`memory-check` сравнивает пиксели и альфу кадров после отделения от атласа, порядок кадров, ограничение кэша и освобождение предпросмотра. [Описание и методика измерения](../docs/fixes/windows-memory.md).

`pet-removal-check` работает только с синтетической библиотекой в `artifacts`: удаление и возврат питомца, переключение активного на Кляксу, защита встроенного питомца, проверка путей и конфликта восстановления, сохранность байтов PNG и пользовательской палитры. Команда: `dotnet run --project tests/pet-removal-check/Check.csproj -c Release -- artifacts/pet-removal-check/current`.

`application-icons-check` извлекает настоящие значки EXE, DOCX и ярлыка с кириллицей и пробелами в пути, проверяет цветной/монохромный предпросмотр, сохранение и повторное открытие формы, список избранного и сферу, явный выбор значка библиотеки, отсутствующий файл и EXE без значка. Открывает тестовый `.lnk`, проверяя аргументы и рабочую папку. Для проверки открытия произвольного файла из списка и сферы временно регистрирует уникальное расширение в `HKCU\Software\Classes` и удаляет его в `finally`; существующие ассоциации не меняются. Дочерний тестовый процесс только записывает маркер в `artifacts`, пользовательские приложения не запускаются. Команда: `dotnet run --project tests/application-icons-check/Check.csproj -c Release -- artifacts/application-icons-check/<новая-папка>`.

```powershell
dotnet build Sputnik.csproj -c Release
dotnet run --project tests/workspace-check/Check.csproj -c Release -- --components
dotnet run --no-build --project tests/workspace-check/Check.csproj -c Release
dotnet run --no-build --project tests/workspace-check/Check.csproj -c Release -- --appearance-only
dotnet run --no-build --project tests/workspace-check/Check.csproj -c Release -- --notes-only
dotnet run --no-build --project tests/workspace-check/Check.csproj -c Release -- --sphere-preview-only
dotnet run --no-build --project tests/workspace-check/Check.csproj -c Release -- --glass-icons-only
dotnet run --no-build --project tests/workspace-check/Check.csproj -c Release -- --clipping-only
./tests/fixed-area-check/Get-Fixtures.ps1
dotnet run --project tests/fixed-area-check/Check.csproj -c Release
dotnet run --project tests/neutral-pose-check/Check.csproj -c Release
```

`--components` проверяет смену страниц попиксельным сравнением, CRUD избранного и напоминаний, форматирование и сохранение заметок, ссылки отправки, ответы API, импорт питомцев, загрузку значков, горячие клавиши и состояния быстрого чата. Остальные режимы проверяют размеры окон, автоцвет, сохранение настроек, размещение меню, сферы и анимации. Временная комбинация Ctrl+Alt+Shift+F24 снимается после теста; автозапуск и пользовательские сочетания не меняются.

Для отдельной проверки сфер на x64 можно обойтись без загрузки пакетов питомцев. Первая команда проверяет переключение, сохранение, размеры кнопок и перелистывание. Она создаёт файл `artifacts/compact-spheres/ui-default/sphere-layouts.png` с обоими вариантами для Кляксы. Чтобы увидеть другого установленного питомца, добавьте его идентификатор после `--spheres`. Вторая команда проверяет размещение у краёв экрана и на мониторах с разными координатами.

```powershell
dotnet run --project tests/desktop-checks/Checks.csproj -c Release -p:UniversalPayload=true -- artifacts/compact-spheres/ui-default x64 --spheres
dotnet run --project tests/fixed-area-check/Check.csproj -c Release -- --spheres-only
```

Проверка сборки для Windows 7 на установленном .NET Framework 4.8:

```powershell
dotnet build Sputnik.csproj -c Release -p:Win7=true -p:PlatformTarget=x64 -p:BaseIntermediateOutputPath=artifacts/win7/obj-x64/
dotnet run --project tests/legacy-smoke/Check.csproj -c Release -p:PlatformTarget=x64
dotnet build Sputnik.csproj -c Release -p:Win7=true -p:PlatformTarget=x86 -p:BaseIntermediateOutputPath=artifacts/win7/obj-x86/
dotnet run --project tests/legacy-smoke/Check.csproj -c Release -p:PlatformTarget=x86
```

Этот прогон не заменяет проверку на настоящих Windows 7/10, реальных API-провайдерах и клиентах соцсетей. Файловые диалоги, автозапуск после входа в Windows и аппаратные конфигурации нескольких мониторов требуют отдельной ручной проверки.

Проверка общей опоры в `fixed-area-check` использует Кляксу и шесть пакетов, включая Песчаного Дозорного. При первом запуске `Get-Fixtures.ps1` загружает около 1 ГБ из библиотеки релизов GitHub, сверяет SHA-256 по `PET/catalog.json` и сохраняет файлы в `artifacts/fixed-area-check/packages`. Для автономного запуска можно положить пакеты в `PET/<id>/exports/<id>.pet` и пропустить загрузку. Тест использует отдельную библиотеку и настройки в `artifacts`. Проверяется реальное переключение каждого идентификатора без подмены отсутствующего питомца Кляксой.

`neutral-pose-check` импортирует пакет v3 с 42 записями и проверяет байтовую сохранность исходных PNG, отклонение некорректных путей, областей и архивов сверх лимита. Настоящий WPF-рендер сравнивает все пиксели первых и последних кадров для двух разных исходных разрешений и viewport на чёрном/белом фоне в четырёх размерах отображения. Промежуточные кадры проверяются отдельно, чтобы исключить замену всей анимации статичным изображением.

Переходы проверяются на перекрывающихся непрозрачных и полупрозрачных цветных участках: premultiplied-цвет и альфа должны смешиваться линейно, фон остаётся прозрачным. Проверяются границы `blendFrames` и сохранение явного нуля.
