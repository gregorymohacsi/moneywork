# Release notes

## [v0.5.0](https://github.com/gregorymohacsi/moneywork/releases/tag/v0.5.0) · 20 December 2026

- Open **File → Data and privacy** for [backup and recovery](docs/getting-started.md#protect-your-records-and-update-safely). Schedule hourly, daily or weekly copies with configurable retention. Schedules run while the file is open and catch up at launch.
- Password protection starts checked for new backups. Restore encrypted and older backups as separate files. Working files and exports remain unencrypted.
- Check database integrity, export all saved tables to JSON and review the latest eligible statement import before undoing it.
- Use **Ctrl + Shift + P** to pause and mask the main workspace for screen sharing.

## [v0.4.0](https://github.com/gregorymohacsi/moneywork/releases/tag/v0.4.0) · 20 December 2026

- Choose [a colour preset](docs/getting-started.md#choose-colours) in View → Appearance or adjust individual colours for text, backgrounds, borders, charts and selections. Preview and reset changes before saving.
- Open the [credit card payoff calculator](docs/getting-started.md#compare-credit-card-payments) from Welcome, Banking, Reports or Property & Debt. Use a card from the file, your own figures or a fictional example.
- See identified interest charges this year. Compare fixed payments or a declining minimum with a monthly top-up and an upfront payment.
- Try amounts with a slider or table. Inspect the balance and interest curves, estimated payoff dates and monthly payment breakdown. No transfers, schedules or budget changes are made.
- Optionally remember settings for each card locally. The standalone calculation is also available through the [local engine](docs/local-api.md#credit-card-payoff).

## [v0.3.0](https://github.com/gregorymohacsi/moneywork/releases/tag/v0.3.0) · 20 December 2026

- Match bank columns during account setup or in the register. Review sample rows and totals, then use the existing statement review for duplicate checks and posting.
- Choose a signed amount, separate debit and credit columns, or an amount and a direction indicator. Change statement date order and number format without changing the money file.
- Read comma, semicolon, tab and pipe exports with optional headers, introductory lines and footers. Remember layouts locally for matching headings.
- Try the fictional two-column example in the Windows ZIP. See the [walkthrough](docs/getting-started.md#map-a-bank-csv) and [local API guide](docs/local-api.md).
- Set a preferred file under **File → Open this file at startup**. Hold Shift at launch to return to Welcome once.
- Optionally preview settled ASB entries through Akahu in an NZD file. Credentials come from Windows Credential Manager. Review and approve each import. See [setup and privacy](docs/getting-started.md#optional-asb-preview).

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
