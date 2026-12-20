# Using Moneywork locally

The desktop and local assistant use the same ledger engine. Personal account names, pay cycles, rules and budget amounts belong in the selected money file. You can keep the same binaries and examples as other users.

Choose the `moneywork-core.exe` supplied with the desktop app. For a single request, run `moneywork-core.exe --assistant "<path to an existing practice file.sqlite>"`. Pass one UTF-8 JSON object on standard input. Read the JSON response and stop if `ok` is false. The local interface requires access to the file. There is no hosted service or web API key.

Start with a practice file and a fictional account. This PowerShell example reads supported actions.

```powershell
'{"version":1,"account_id":0,"action":{"type":"capabilities"}}' | .\moneywork-core.exe --assistant '.\Practice.sqlite'
```

## Budget setup

Read `budget_basis` with an ISO `date` and check the current period. Preview targets first. Month keys use the first day of the month. An anchor of 7 in this example sets a period from 7 February to 6 March.

```json
{
  "version": 1,
  "account_id": 0,
  "action": {
    "type": "preview_budget_setup",
    "month": "2027-02-01",
    "anchor_day": 7,
    "text": "Income / Salary\t2100.00\nExpense\tHousehold / Power\t91.35\nBooks=16"
  }
}
```

Read the returned `data.review`, including dates, existing targets and proposed cents. Only after approving the exact changes, use `save_budget_setup` with the intact `review` object, selected zero-based `rows` and `approve` set to true. This action fills missing targets for a period and can change the saved budget basis. It leaves the transaction register alone. To update an existing target across periods, review `category_year` and use its separate `save_category_year` action. Verify the result with `budget_plan_view` for an account or `budget_year` for the file.

## Mapped CSV imports in v0.3

1. Read a local statement into a string. Send `inspect_csv` with `text` and file scope (account ID 0). Its `columns` contain headers, samples, a suggested mapping and, for named headers, a layout key. You can also supply an explicit `layout`.
2. Adjust the suggestion. Indices are zero-based. Unused fields can be null. Send `preview_csv` with the original `text` and `csv_mapping` at file scope. Check the totals and first six entries.
3. Choose the correct account from `accounts`. Use its numeric ID for `preview_import` with `format` set to `csv`, the same text and mapping, and a short `source_name`. Review the full result and duplicate evidence.
4. To prepare a draft, pass the same input to `draft_import` with the reviewed `fingerprint` and `expected_revision`. Drafting stores local evidence. Completing an import requires a separate `commit` with the token, explicit row choices, any duplicate decisions and approval. The desktop review handles these steps.

A mapping for a file with Date, Merchant, Out, In and Reference in that order might look like this.

```json
{
  "layout": {"delimiter": ";", "skip": 0, "header": true, "footer": 0},
  "date": 0, "payee": 1, "debit": 2, "credit": 3, "memo": 4,
  "dates": "dmy", "numbers": "comma", "reverse": false
}
```

Use `amount` for a signed column, optionally with `direction`. Use `debit` and `credit` for a split layout. Other optional columns are `id`, `currency` and `bank_type`. Date orders are `ymd`, `mdy` and `dmy`. Decimal choices are `dot` and `comma`.

The local assistant accepts requests up to 4 MiB including JSON encoding. Working files and plain backups are unencrypted. Password protection for backups is available in the desktop app. Keep requests, statement contents, financial reports and real screenshots out of public issues and source control.

## Credit card payoff

Run the engine from the extracted folder. It reads one JSON object on standard input and returns a comparison without opening a money file.

```powershell
'{"balance_cents":320000,"as_of":"2027-01-05","first_due":"2027-02-05","annual_rate_bps":1590,"payment":{"mode":"fixed","monthly_cents":15000},"extra_cents":5000,"upfront_cents":0}' | .\moneywork-core.exe --card-paydown
```

Amounts are integer cents and rates are basis points. This fictional $3,200 balance at 15.90% compares $150 a month with $200 a month. The extra $50 saves an estimated $166.25 in interest. For a 3% payment with a $10 floor, replace the payment object with `{"mode":"minimum","percent_bps":300,"floor_cents":1000}`.

See [the calculation assumptions and limits](getting-started.md#compare-credit-card-payments) before interpreting the monthly schedules.
