# GroupLoader

Dev-only console tool. The master client list is the source for the new breakdown by sub-account and group.

- **`--plan`** (default; writes nothing to the database) reads the list and the CRM and writes two workbooks:
  - `<input> - Rows to Review.xlsx`: problems inside the list only, for the business.
  - `<input> - CRM Lives to Update.xlsx`: every sub-account / LOB / program whose CRM lives must change to equal
    the list total, for the business to approve.
- **`--apply --approved <file>`** recomputes the plan and applies it in three steps, then writes the review
  workbook again with the results. A line is applied only when its numbers still equal the recomputed plan.
  1. Keys with no group ever and an approved CRM change: one transaction per key,
     `crm.usp_LifeCounts_Deactivate` (if a row is open) then `crm.usp_LifeCounts_Insert`.
  2. One `crm.usp_LoadClientGroups` call for every key with no group ever that is ready.
  3. Keys that have groups, one at a time: the CRM change (if any) and the load of that key's rows in one
     transaction, committed only when the load answers Loaded; otherwise the whole key is rolled back.

  A "Set to 0" key keeps its groups: its rows are loaded with 0 lives.

It refuses to run against anything other than `sql-yh-dev-eus-01` / `yhcore_latest`. "Today" is
`dbo.GetEasternDate()`, read once at start: every CRM change and every group load takes effect today, so there
is no effective-date option (`--effective-date` is refused). It never writes to `dbo.Clients`.

## Set up once

The connection string is kept in user secrets and uses your Entra ID sign-in (no password):

```bash
cd GroupLoader
dotnet user-secrets set "ConnectionStrings:yhcore" "Server=<server>;Database=yhcore_latest;Authentication=Active Directory Default;Encrypt=True;"
```

## Run

```bash
dotnet run -- --file "<master list.xlsx>" [--out "<review workbook.xlsx>"]
```

```bash
dotnet run -- --file "<master list.xlsx>" --apply --approved "<approval workbook returned>" [--dry-run] [--out "<path>"]
```

| Option | Meaning |
|---|---|
| `--file` | The master client list (first worksheet; columns found by header text). Required. |
| `--plan` | The default: the two workbooks, nothing written to the database. |
| `--apply` | Apply the approved CRM changes and load the groups. Needs `--approved`. |
| `--approved` | The approval workbook the business sent back; deleted rows are not applied. |
| `--dry-run` | Apply only: everything inside one transaction that is rolled back; the workbook says nothing was saved. |
| `--out` | Review workbook path. Default: `<input name> - Rows to Review.xlsx` next to the input. |

Exit code 0 when the run finished, 1 when it stopped (the console says why).
