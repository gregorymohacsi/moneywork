# Release notes

## [v0.2.0](https://github.com/gregorymohacsi/moneywork/releases/tag/v0.2.0) · 20 December 2026

- Choose NZD, AUD, CAD, EUR, GBP or USD for a new money file. Existing NZD files keep their original units.
- Check the file currency in the register, budgets, reports and exports. Review the [currency guide](docs/getting-started.md#choose-a-currency) before importing a statement.
- Stop statement imports that declare a different currency. Use amounts in the file currency for receipts and valuations.
- Use scheduled dates and take-home pay outside NZD files. Each file uses a single currency without exchange-rate conversion.
- Preview date order, decimal point or comma and the first day of the week during setup. Change them later in **View → Regional settings**.
- Read CSV files with commas or semicolons. Check the regional date order and signed amounts in the review before saving.
- Choose income, bills and budget setup after the first account, or skip them. The bill checklist falls back to the file’s budget period when it has no payday information.
- Remove employer-specific labels and special treatment of individual institutions. New files start with a zero cash reserve until you choose one.

## [v0.1.0](https://github.com/gregorymohacsi/moneywork/releases/tag/v0.1.0) · 20 December 2026

First public Windows x64 release.

- Start a local NZD money file or explore the built-in household and its car-repair scenario.
- Practise importing a CSV, review transactions, reconcile a statement and adjust register scrolling.
- Track bills, pay cycles, budgets, investments, assets and debts.
- Create a backup and restore it as a separate copy.

The Windows ZIP is portable and unsigned. It includes the app, its local engine, a practice statement, a quick-start guide and licences. This release has in-app reminders, manual entry and local file import. It has no live bank feed or hosted account service.
