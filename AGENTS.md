## Agent skills

### Issue tracker

Issues and specs are tracked as local markdown files under `.scratch/<feature>/`. See `docs/agents/issue-tracker.md`.

### Triage labels

Default canonical triage labels (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`). See `docs/agents/triage-labels.md`.

### Domain docs

Single-context layout (`GLOSSARY.md` + `docs/adr/` at the repo root). See `docs/agents/domain.md`.

## Workspace Scope
- Вся новая разработка, рефакторинг и правки кода выполняются строго внутри директории `HW2_Shvaiko_V2/Task_3/`.
- Директории `HW2_Shvaiko_V2/Task_1/` и `HW2_Shvaiko_V2/Task_2/` являются эталонными — изменять или удалять в них файлы запрещено без явного запроса пользователя.

## Versioning Policy

Единый источник версии (SemVer 2.0.0) — `HW2_Shvaiko_V2/Task_3/Properties/AssemblyInfo.cs` (`Task_3.Tests` версионируется независимо). Подробная спецификация — `.scratch/app-versioning/spec.md`.

Перед каждым коммитом, меняющим продакшн-код в `HW2_Shvaiko_V2/Task_3/`, обновляй все три версионных атрибута синхронно один раз на коммит:

| Тип коммита (приоритет при смешанном: `feat` > `fix` > `refactor`/`perf`) | Изменение версии `0.MINOR.PATCH-beta.N` |
| --- | --- |
| `feat` | `0.(MINOR+1).0-beta.1` |
| `fix` | `0.MINOR.(PATCH+1)-beta.1` |
| `refactor`, `perf` | `0.MINOR.PATCH-beta.(N+1)` |
| `docs`, `test`, `chore` (без изменений продакшн-кода `Task_3`) | Без изменений |

Синхронизация атрибутов в `Properties/AssemblyInfo.cs`:
- Бета (`0.MINOR.PATCH-beta.N`): `AssemblyVersion("0.MINOR.0.0")`, `AssemblyFileVersion("0.MINOR.PATCH.N")`, `AssemblyInformationalVersion("0.MINOR.PATCH-beta.N")`.
- Стабильный релиз (`MAJOR.MINOR.PATCH`): `AssemblyVersion("MAJOR.MINOR.0.0")`, `AssemblyFileVersion("MAJOR.MINOR.PATCH.0")`, `AssemblyInformationalVersion("MAJOR.MINOR.PATCH")`.
- Выход из беты (`1.0.0`) и любое изменение `MAJOR` выполняются только по явному запросу пользователя.
