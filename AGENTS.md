## Agent skills

### Issue tracker

Issues and specs are tracked as local markdown files under `.scratch/<feature>/`. See `docs/agents/issue-tracker.md`.

### Triage labels

Default canonical triage labels (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`). See `docs/agents/triage-labels.md`.

### Domain docs

Single-context layout (`GLOSSARY.md` + `docs/adr/` at the repo root). See `docs/agents/domain.md`.

## Workspace Scope
- Вся новая разработка, рефакторинг и правки кода выполняются строго внутри директорий `HW2_Shvaiko_V2/Task_4/` и `HW2_Shvaiko_V2/Task_4.Tests/`.
- Директории `HW2_Shvaiko_V2/Task_1/`, `HW2_Shvaiko_V2/Task_2/`, `HW2_Shvaiko_V2/Task_3/` (включая `HW2_Shvaiko_V2/Task_3/Task_3.Tests/`) являются эталонными — изменять или удалять в них файлы запрещено без явного запроса пользователя.

## Build, Test & Publish

- Сборка (`Release`): `dotnet build HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release`
- Тестирование: `dotnet test HW2_Shvaiko_V2/Task_4.Tests/Task_4.Tests.csproj -c Release`
- Публикация в один автономный `.exe` (`win-x64`): `dotnet publish HW2_Shvaiko_V2/Task_4/Task_4.csproj -c Release -p:PublishProfile=PortableWin64`

## Versioning Policy

Единый источник версии (SemVer 2.0.0) — `HW2_Shvaiko_V2/Task_4/Properties/AssemblyInfo.cs` (`Task_4.Tests` версионируется независимо; `GenerateAssemblyInfo=false` в `Task_4.csproj`). Подробная спецификация — `.scratch/app-versioning/spec.md` и `.scratch/task4-dotnet11-migration/spec.md`.

Перед каждым коммитом, меняющим продакшн-код в `HW2_Shvaiko_V2/Task_4/`, обновляй все три версионных атрибута синхронно один раз на коммит:

| Тип коммита (приоритет при смешанном: `feat` > `fix` > `refactor`/`perf`) | Изменение версии `0.MINOR.PATCH-beta.N` |
| --- | --- |
| `feat` | `0.(MINOR+1).0-beta.1` |
| `fix` | `0.MINOR.(PATCH+1)-beta.1` |
| `refactor`, `perf` | `0.MINOR.PATCH-beta.(N+1)` |
| `docs`, `test`, `chore` (без изменений продакшн-кода `Task_4`) | Без изменений |

Синхронизация атрибутов в `Properties/AssemblyInfo.cs`:
- Бета (`0.MINOR.PATCH-beta.N`): `AssemblyVersion("0.MINOR.0.0")`, `AssemblyFileVersion("0.MINOR.PATCH.N")`, `AssemblyInformationalVersion("0.MINOR.PATCH-beta.N")`.
- Стабильный релиз (`MAJOR.MINOR.PATCH`): `AssemblyVersion("MAJOR.MINOR.0.0")`, `AssemblyFileVersion("MAJOR.MINOR.PATCH.0")`, `AssemblyInformationalVersion("MAJOR.MINOR.PATCH")`.
- Выход из беты (`1.0.0`) и любое изменение `MAJOR` выполняются только по явному запросу пользователя.
