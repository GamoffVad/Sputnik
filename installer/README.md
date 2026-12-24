# Сборка установщика «Спутника»

## Универсальная сборка для Windows 7–11

Один файл содержит четыре варианта приложения и общие ресурсы Кляксы. Установщик сам определяет систему и разрядность. Для установки интернет не требуется. Чат и сетевая синхронизация по-прежнему требуют доступа к выбранному серверу.

| Система | Вариант | Что входит в установщик |
| --- | --- | --- |
| Windows 7, включая RTM 7600 без SP1, Windows 8, 8.1 и Windows 10 до сборки 17763 | x86 или x64, .NET Framework 4 | Автономные пакеты .NET 4 Full и KB2468871, отдельный компонент для HTTPS, SFTP и архивов .pet |
| Windows 10 от сборки 17763 и Windows 11 | x86 или x64 по разрядности системы | Самодостаточная сборка с .NET 10 и WPF |

На чистой Windows 7 мастер при необходимости запрашивает повышение прав для установки компонентов Microsoft. При запросе перезагрузки перезагрузите компьютер и запустите тот же файл повторно. SP1 установщик не добавляет. В старой сборке запросы HTTPS проходят проверку имени и цепочки сертификатов. Компонент связи использует доверенные корни Windows и встроенный набор Mozilla. Перед первым подключением к SFTP проверьте отпечаток ключа сервера.

### Сборка и проверка

На компьютере разработчика нужны Windows x64, PowerShell 7, Git, .NET SDK 10, Inno Setup 7 и доступ в интернет для первой сборки. Сценарий читает версию из `Sputnik.csproj`. Запустите его в корне проекта.

~~~powershell
& .\installer\Build-Universal.ps1
~~~

Готовый файл `SputnikSetup-<версия>-windows-universal.exe` и контрольная сумма SHA-256 находятся в папке `artifacts/universal/v<версия>`. На другой компьютер достаточно перенести EXE.

Сценарий Build-Transport.ps1 проверяет SHA-256 всех загружаемых компонентов, применяет закреплённые исправления [go-win7](https://github.com/XTLS/go-win7) в отдельном каталоге сборки и запускает тесты для обеих архитектур. Установленная в системе среда Go не меняется. Build-Universal.ps1 проверяет подписи и контрольные суммы установщиков Microsoft.

Для функциональных тестов нужны Python, Paramiko и Pillow. Вариант без параметра -Online обращается только к тестовым серверам на этом компьютере. С параметром -Online выполняется также анонимный GET к публичному API GitHub.

~~~powershell
dotnet test .\tests\Sputnik.UnitTests\Sputnik.UnitTests.csproj -c Release -p:UniversalPayload=true
& .\tests\desktop-checks\Test-Payload.ps1
& .\tests\legacy-smoke\Test-Installer.ps1
& .\tests\legacy-smoke\Test-Universal.ps1 -Online
~~~

Сценарий `Test-Payload.ps1` проверяет окна с обеими поставляемыми версиями .NET 10 и сохраняет снимки в `artifacts/universal/ui` и `ui-x86`. Параметр `-InstalledPet` принимает список идентификаторов установленных питомцев. Для проверки всех кадров в старых сборках передайте `Test-Universal.ps1` список каталогов с файлами `pet.json` в параметре `-PetDirectory`.

Сценарий `Test-Installer.ps1` моделирует версии Windows, состояния реестра и ответы установщиков Microsoft. Для проверки на чистой Windows 7 RTM запустите EXE без сети, смените питомца и сохраните заметку. После подключения к сети проверьте ответ модели и обмен между двумя устройствами. Журналы установки доступны в `%LOCALAPPDATA%\Sputnik.Desktop\logs`, журналы приложения в `%LOCALAPPDATA%\Sputnik\logs`.

### Отдельная сборка для Windows 10 и 11 x64

Нужны .NET SDK 10 и [Inno Setup 7](https://jrsoftware.org/isdl.php). Выполните в PowerShell из корня репозитория. Укажите версию выпуска и путь к вашему `ISCC.exe`.

```powershell
$version = '1.3.14'
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
$payload = Join-Path $PWD "artifacts\installer-payload-$version"
$out = Join-Path $PWD "artifacts\installer-$version"

dotnet publish .\Sputnik.csproj -c Release -r win-x64 --self-contained true -p:Version=$version -o $payload
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& .\installer\Prepare-Payload.ps1 -PublishDir $payload
& $iscc "/DAppVersion=$version" "/DPublishDir=$payload" "/DInstallerOutput=$out" /DVersionedOutput=1 .\installer\Sputnik.iss
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
```

Установщик `SputnikSetup-<версия>-win10-win11-x64.exe` появится в папке `$out`. При первой установке можно выбрать папку. По умолчанию используется `%LOCALAPPDATA%\Programs\Sputnik`. Обновление использует прежнюю папку, ярлыки и запись в списке приложений. В комплекте только Клякса. [Другие питомцы](pets/README.md) публикуются отдельными .pet рядом с установщиками в файлах релиза. Перед заменой ресурсов установщик сохраняет старую библиотеку; приложение переносит активного прежнего встроенного питомца в пользовательскую библиотеку. Заметки и настройки не меняются.

Журналы установки сохраняются в `%LOCALAPPDATA%\Sputnik.Desktop\logs`. Файл `.log` содержит этапы установки, файл `.txt` — подробный журнал Inno Setup. Путь к исходному подробному журналу в `%TEMP%` указан в первой строке файла `.log`.

Сборка установщика требует интернета для загрузки зависимостей. Готовый установщик работает офлайн. .NET встроен в приложение, все окна созданы на WPF.

Удаление доступно в разделе «Установленные приложения» в параметрах Windows. Пользовательские данные в `%LOCALAPPDATA%\Sputnik` сохраняются.

## Отдельные установщики для Windows 8, 8.1 и 10

Для Windows 8.0, 8.1 и всех выпусков Windows 10, включая 1507 и 1511, предусмотрены два офлайн-установщика. SP1 не требуется. Для 64-разрядной Windows выберите `SputnikSetup-<версия>-win8-win10-x64.exe`, для 32-разрядной — `SputnikSetup-<версия>-win8-win10-x86.exe`. В файлах будущих выпусков на GitHub им соответствуют `Sputnik-<версия>-Windows-8-10-x64.exe` и `Sputnik-<версия>-Windows-8-10-x86.exe`.

| Система | Сборка приложения | Минимальная версия .NET Framework |
| --- | --- | --- |
| Windows 8.0 | `net461` | [4.6.1](https://learn.microsoft.com/ru-ru/dotnet/framework/migration-guide/versions-and-dependencies#net-framework-461) |
| Windows 8.1, Windows 10 | `net462` | [4.6.2](https://support.microsoft.com/en-us/servicing/dotnetframework/2017/11/the-net-framework-4-6-2-offline-installer-for-windows) |

Мастер определяет систему и использует уже установленную версию .NET Framework, если она подходит. Оба пакета Microsoft входят в установщик. Если требуется обновить .NET Framework, Windows может запросить права администратора и перезагрузку. После перезагрузки запустите мастер повторно.

Windows 8.0 поддерживается экспериментально. Microsoft [прекратила поддержку .NET Framework 4.6.1](https://dotnet.microsoft.com/ru-ru/download/dotnet-framework/net461), а часть библиотек поставляется для .NET Standard 2.0 без гарантий совместимости с 4.6.1. На Windows 10 x64 начиная с 1809 предпочтителен основной установщик со встроенным .NET.

Сборка из корня проекта в PowerShell 7 с .NET SDK 10 и Inno Setup 7 создаёт оба файла в `artifacts/compat/v<версия>`. Параметр `-Architecture x64` или `-Architecture x86` ограничивает сборку одной разрядностью.

```powershell
$version = ([xml](Get-Content -Raw .\Sputnik.csproj)).Project.PropertyGroup[0].Version
.\installer\Build-Windows8-10.ps1 -Version $version `
  -Compiler "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
```

Для проверки на чистой системе убедитесь, что в журнале есть нужная строка `Required .NET Framework`, запустите питомца и проверьте сохранение настроек. При повторной установке мастер должен пропустить установку .NET Framework. Проверки WPF в CI запускают обе сборки на современной Windows и не заменяют этот тест на старой системе.

## Отдельные установщики для Windows 7 SP1

Отдельная сборка работает на .NET Framework 4.8. В каждом установщике есть автономный пакет .NET Framework 4.8. Для установки .NET Framework может потребоваться пароль администратора и перезагрузка.

На Windows 7 SP1 должны быть установлены обновления [стека обслуживания и поддержки SHA-2](https://support.microsoft.com/help/4474419) и [компонента D3DCompiler](https://support.microsoft.com/help/4019990). Выберите `SputnikSetup-<версия>-win7-x64.exe` для 64-разрядной Windows 7 или `SputnikSetup-<версия>-win7-x86.exe` для 32-разрядной. Клякса выбирается при первом запуске. Папка журналов та же, её можно открыть кнопкой **Журналы установки** в мастере.

Для сборки нужны .NET SDK 10 и Inno Setup 7. Следующая команда собирает оба варианта в `artifacts/win7/v1.3.14`. Параметр `-Architecture x64` или `-Architecture x86` собирает один вариант.

```powershell
.\installer\Build-Windows7.ps1 -Version '1.3.14' `
  -Compiler "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
```

## Отдельные пакеты

После сборки установщиков выполните `./installer/Build-Pet-Packages.ps1 -OutputDir artifacts/release`. Скрипт копирует исходные PNG без перекодирования, добавляет палитры в manifest.json и получает обоих ниндзя по закреплённым URL с проверкой SHA-256. Для локальных проверенных файлов укажите `-NinjaPackage <путь>` и `-ClothNinjaPackage <путь>`. Каталог `pets.json` и все шесть отдельных `.pet` входят в файлы релиза; Клякса встроена в приложение. В исходный Git большие новые пакеты не добавляются.
