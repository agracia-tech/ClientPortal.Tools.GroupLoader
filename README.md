# GroupLoader

Dev-only console tool. When the business sends the master client list back, one command:

1. loads every row that is right into **dev** yhcore through `crm.usp_LoadClientGroups`, and
2. writes a review workbook, in plain words, listing the rows that could not be loaded, why, and what to change.

It refuses to run against anything other than `sql-yh-dev-eus-01` / `yhcore_latest`. It never writes to
`crm.LifeCounts` or `dbo.Clients`.

## Set up once

The connection string is kept in user secrets and uses your Entra ID sign-in (no password):

```bash
cd GroupLoader
dotnet user-secrets set "ConnectionStrings:yhcore" "Server=<server>;Database=yhcore_latest;Authentication=Active Directory Default;Encrypt=True;"
```

## Run

```bash
cd GroupLoader
dotnet run -- --file "<path to master list.xlsx>" [--effective-date yyyy-MM-dd] [--dry-run] [--out "<path>"]
```

| Option | Meaning |
|---|---|
| `--file` | The master client list (first worksheet; columns found by header text). Required. |
| `--effective-date` | Needed when a sub-account/LOB/program already has groups. |
| `--dry-run` | Runs the load inside a transaction that is rolled back; the workbook says nothing was saved. |
| `--out` | Review workbook path. Default: `<input name> - Rows to Review.xlsx` next to the input. |

Exit code 0 when the run finished, 1 when it stopped (the console says why).

## Workbook tabs

- **Read me**: the counts and what is asked of the business.
- **Rows to review**: the business's own columns plus *What we found*, *What we need from you*, *What we have on record*.
- **Corrected by us**: rows whose YH Client Parent # we replaced with the parent on record.
- **Not active**: rows with 0 lives, treated as turned off.
- **For our team**: only when the load returned something the business cannot fix.
