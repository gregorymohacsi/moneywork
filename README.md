# Moneywork

**A local household budget and account register for Windows, built around paydays.**

Choose [currency and regional settings](docs/getting-started.md#choose-a-currency) when you create a file. Moneywork supports NZD, AUD, CAD, EUR, GBP and USD. Each file uses one currency. The app works offline and leaves exchange rates out of the calculation.

**New in v0.5.0** · [Protect and recover your records](docs/getting-started.md#protect-your-records-and-update-safely). Schedule password-protected backups, restore a separate copy, check integrity, export the full ledger and undo an eligible import. Press **Ctrl + Shift + P** for screen privacy.

[Compare credit card payments](docs/getting-started.md#compare-credit-card-payments). Try the calculator from Welcome without opening a file, or choose a card in Moneywork. See how much interest you could save and when the balance could reach zero. [Choose a preset or customise colours](docs/getting-started.md#choose-colours) in **View → Appearance**.

[Map a bank CSV](docs/getting-started.md#map-a-bank-csv) by date, description and amount, or use separate money-out and money-in columns. Try the [split-column example](examples/Example%20split%20columns.csv). You can also [open your usual file automatically](docs/getting-started.md#open-your-usual-file-automatically).

[**Download for Windows x64**](https://github.com/gregorymohacsi/moneywork/releases/latest) · [Website and interactive tour](https://gregorymohacsi.github.io/moneywork/) · [Getting started](docs/getting-started.md) · [All releases](https://github.com/gregorymohacsi/moneywork/releases) · [Build from source](CONTRIBUTING.md)

Moneywork helps you answer a practical question. After groceries, power and the other bills come out, how much cash will be left on payday?

![Fictional household on 8 February with $2,884.48 posted, $187 in bills and $2,697.48 left after bills](docs/images/home.png)

## Try it in two minutes

1. On the [latest release](https://github.com/gregorymohacsi/moneywork/releases/latest), download the **Windows x64 ZIP** under Assets. Choose the file whose name starts with `Moneywork-v`.
2. Right-click the ZIP, choose **Extract All**, then open **Moneywork.exe**. Keep both programs together. The portable app is unsigned.
3. Choose **Explore a fictional household**. Click **Sample everyday** for the register, or try **Budget → Cash-flow scenario comparison** to see what a $480 car repair does before payday.

The demo starts fresh each time. There's also a [five-entry practice statement](examples/Example%20statement.csv) in the ZIP. The [walkthrough](docs/getting-started.md) takes you from an empty file to a checked closing balance.

## Set up a money file

Choose **Create a new money file**. Check the preview, save the file and add your first account. Import a statement now or leave that step blank. You can enter income, add bills and start a budget when you’re ready.

![Currency and region setup showing euros, day-first dates, a decimal comma and Monday as the first day of the week](docs/images/setup.png)

**View → Regional settings** changes the date format, number format and first day of the week for the open file. Currency stays fixed. Existing v0.1.0 files and the temporary demo stay in NZD.

## What you can do

- **Banking** · Enter transactions, import statements, review possible duplicates, split purchases and reconcile accounts.
- **Planning** · Set monthly or pay-cycle budgets, check actual spending, and compare a forecast with a what-if scenario.
- **Bills and income** · Track recurring payments and paydays. Portable reminders are visible in the app.
- **Investing and net worth** · Record dated valuations, check contributions and follow assets and debts over time.

![CSV column mapper with a fictional split-column statement and a preview of money in and out](docs/images/csv-mapping.png)

![Fictional card payoff with a monthly top-up and a comparison of interest costs](docs/images/card-paydown.png)

## Where the data goes

Your money file is a local SQLite database. Moneywork works offline without sign-in, telemetry or hosted sync. The optional [ASB preview](docs/getting-started.md#optional-asb-preview) connects to Akahu only when you request a preview in an NZD file. You choose where to save files. A synced folder can still upload them through your own sync software.

**Working files, restored copies, exports and plain backups are unencrypted.** Store backup passwords separately. Use a private folder. Back up before importing or updating, and check balances against your records. Please use fictional examples in [issues](https://github.com/gregorymohacsi/moneywork/issues).

See [Using Moneywork locally](docs/local-api.md) for local API examples covering budget setup and CSV review.

## Project

The latest stable checkpoint is [v0.5.0](https://github.com/gregorymohacsi/moneywork/releases/tag/v0.5.0). This is an early release for Windows x64. The desktop app uses WPF and the Rust engine runs alongside it. See [building and contributing](CONTRIBUTING.md), [release notes](CHANGELOG.md) and the [MIT licence](LICENSE). Third-party notices are included with the Windows download.
