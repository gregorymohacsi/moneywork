# Getting started with Moneywork

## Download and open

Use a 64-bit Windows PC with .NET Framework 4.8. Download the Windows x64 ZIP from [Releases](https://github.com/gregorymohacsi/moneywork/releases/latest). GitHub also lists source archives for developers.

The app is unsigned. To check a downloaded file, open PowerShell in its folder and run this command, replacing the filename if you downloaded a different version.

```powershell
Get-FileHash -Algorithm SHA256 .\Moneywork-v0.3.0-windows-x64.zip
```

Compare the result with the release's `.sha256` file. If they differ, discard that download. The checksum checks the downloaded bytes. It does not verify the publisher's identity.

Choose **Extract All** and open **Moneywork.exe** in the extracted folder. Leave `moneywork-core.exe` beside it. You can move the whole folder later.

![Moneywork welcome window with the fictional household highlighted](images/welcome.png)

## Take the demo for a spin

**Explore a fictional household** opens on 8 February 2027. These dates are fixed so everyone can follow the same example.

| Try this | What to look for |
| --- | --- |
| Start on **Home** | The everyday account holds $2,884.48. Groceries of $82 and electricity of $105 leave $2,697.48 after bills. |
| Select **Sample everyday** | Look for Harbour Books on 8 February. Its $18.50 purchase is waiting for a category. |
| Choose **Budget → Cash-flow scenario comparison** | Under **Dated cash-flow scenario**, try **Car repairs before payday**. The repair on 15 February lowers the projected low to $2,217.48, below the $2,300 buffer. |
| Choose **File → Open sample demo** | A fresh copy opens. Your experiments stay separate from other money files. |

The demo uses a temporary file that Moneywork tries to delete on normal exit. Keep real information out of the demo.

## Practise with the included CSV

1. Choose **File → New money file** or **Create a new money file** at startup. Select a currency. For this exercise, choose **YYYY-MM-DD** and **Decimal point**. Choose **Continue**. Save the file as `Practice.sqlite` outside the extracted app folder.
2. Name the account **Practice** and choose **Everyday**. Enter **2027-01-01** as the opening date and **500.00** as the opening balance. Leave the institution empty.
3. Choose **Next → Browse**, select `Example statement.csv` beside the two programs, then choose **Next**. Check the suggested columns and choose **Review statement**.
4. Check all five entries. The example has 1,250 of income and 150 of payments in your file currency. Enter **1600.00** under **Statement closing** and check for a zero difference.
5. Choose **Finish**. Close and reopen `Practice.sqlite` with **Open an existing money file**. The five entries and 1,600.00 balance should still be there in your chosen currency.

## Open your usual file automatically

Open the file once, then choose **File → Open this file at startup**. This saves the path on this PC. Opening another file or trying the demo leaves your choice in place. To remove it, choose **File → Show welcome at startup**.

Hold **Shift** while launching, or run `Moneywork.exe --welcome`, to skip the shortcut once. If the file is missing or unreadable, Moneywork returns to Welcome. Use **Open an existing money file** to find a moved file, check it and set it as the startup file again. The temporary demo cannot be pinned.

## Optional ASB preview

**Banking → Refresh ASB** is available in local NZD files. It can link one ASB everyday or savings account per file. Skip this section to keep using Moneywork offline. You can use CSV, OFX, QFX or QIF without an Akahu account.

1. Use your own [Akahu personal app](https://developers.akahu.nz/docs/personal-apps) with access to the intended account, balances and transactions. Check the access you grant. Keep the App ID Token and User Access Token private. You’ll also need the linked account’s Akahu ID (`acc_…`), available from the [account list](https://developers.akahu.nz/reference/get_accounts).
2. Open **Credential Manager → Windows Credentials → Add a generic credential** in Windows. Add the two entries below, using `Moneywork` as the username and the corresponding token as the password. Moneywork uses these credentials for your Windows user across files. Keep tokens out of money files, screenshots and bug reports.

   | Internet or network address | Password |
   | --- | --- |
   | `Moneywork.Akahu.App` | App ID Token |
   | `Moneywork.Akahu.User` | User Access Token |

3. Back up the money file. Check the file and destination account, choose **Banking → Refresh ASB**, enter the Akahu account ID and confirm the pairing. Pick up to 31 New Zealand calendar days. **Preview settled entries** connects to Akahu. It reads the account and [settled transactions](https://developers.akahu.nz/reference/get_accounts-id-transactions) held by Akahu. Moneywork never initiates payments or runs a background sync.
4. Check the balance timestamp, entries and possible duplicates. Choose **Import selected** to save reviewed entries and the link. Cancel to leave the money file alone. A failed or incomplete preview posts nothing. For large exports, try a shorter range or import a statement.

Only preview into a file you trust. The account ID, import history and balance information can be present in that file and its backups. The tokens stay in Windows Credential Manager between uses. Remove both credentials to disable local access. Manage or revoke the connection separately in Akahu.

## Map a bank CSV

You can use the mapper when opening an account or from **Banking → Import statement** in the selected account.

![A fictional CSV mapped to date, description, two amount fields, a memo, a bank ID and a currency](images/csv-mapping.png)

1. Check the separator and whether the first row has headings. Moneywork reads comma, semicolon, tab and pipe separators. Use **View source** to see numbered lines, then skip introductory or trailing lines if needed. Skipping lines removes them from the review.
2. Select **Date** and **Payee / description**. Each list includes a column number, any heading and an example. These numbers also distinguish repeated headings. Select the statement’s date order and number format independently of your file preferences.
3. Match the amount layout using the table below. Check a known purchase and deposit. **Reverse money in and out** flips every sign for statements that list purchases as positive.
4. Optionally select a memo, transaction ID, currency code and transaction type. Leave the ID blank unless it is stable and unique. A reference or cheque number can repeat. Check the currency even when no column declares it.
5. Read the first six rows and the totals for the entire file. A line error needs attention before continuing. If you tick **Remember these columns on this PC**, the app saves the column choices and formats when you continue. It matches the exact headings, delimiter and file currency. This preference contains no example values or filenames. Untick it and continue to forget the layout. Headerless files are mapped each time.
6. Choose **Review statement**. Check the full list, resolve possible duplicates, then choose **Import selected**. Use **Change columns** to return to mapping before importing. In account setup, use **Back** to return to the file step. You can still cancel without posting any entries.

| Statement layout | How to map the amounts |
| --- | --- |
| One signed amount | Use the transaction amount. A running balance is a different column. |
| Money out and money in | Map both columns. A blank or zero on the opposite side is fine. Two nonzero amounts on the same row stop the import. |
| Amount and debit / credit indicator | Choose the amount and the column containing debit/credit, D/C, DR/CR, out/in, withdrawal/deposit, payment/receipt or minus/plus. |

### Practice with two amount columns

Create a fresh practice account with an opening balance of 500 on 1 January 2027. Choose [Example split columns.csv](../examples/Example%20split%20columns.csv) from the Windows ZIP. Check **Semicolon**, one skipped top line, headings on, day first and decimal comma. Map **Money Out** and **Money In**. Five entries should show 150 out, 1,250 in and a closing balance of 1,600. Use a separate practice account from the first example.

The mapper handles one table per file, up to 256 columns and 3 MiB. Use UTF-8 where possible. Windows-1252 is a fallback for older exports. A quoted field may contain separators or line breaks. For multiple accounts or currencies, export each separately. Convert spreadsheets to CSV first. The app does not read a PDF as a transaction table.

## Choose a currency

Moneywork v0.2.0 lets you create files in New Zealand dollars (NZD), Australian dollars (AUD), Canadian dollars (CAD), euros (EUR), British pounds (GBP) or US dollars (USD). Windows supplies the initial suggestions. If your currency is absent, choose a supported currency only if your records use it.

![The setup wizard with EUR and a decimal comma selected](images/setup.png)

Choose the currency when creating a file. Check the three-letter code at the bottom of the window, especially when two currencies share the dollar sign. Every account, target, transfer and report in that file uses the same currency. Create a separate file if you need to keep records in another currency. Reports stay separate.

- **Existing files** keep their NZD amounts. The fictional demo stays in NZD. Files in other currencies require v0.2.0 or a compatible newer version, including when restoring backups.
- **Amounts** use a decimal point or comma and up to two decimal places. Type amounts without thousands separators. For a decimal comma, enter `500,00` and `1600,00` for the practice exercise.
- **Imports** check the OFX or QFX `CURDEF` and recognised CSV currency columns, including `Currency` and `Currency Code`. A mismatch stops the import. When a statement has no currency, Moneywork treats the amounts as the file currency. Check this before saving.
- **Overseas purchases** use the amount your bank actually posted. For example, if a USD 30 order appears as AUD 46.25 on an Australian statement, enter AUD 46.25 in the AUD file and put “USD 30” in the memo. Moneywork does not apply exchange rates.
- **Pay and holidays** use scheduled dates and take-home pay outside NZD files. NZ salary estimates and national working-day adjustments are available only for NZD.

## Regional settings

Choose each format independently. The preview shows exactly how a date and an amount will look. After setup, use **View → Regional settings** and choose **Save** to reopen the workspace with your changes. Finish any transaction you’re editing first. These settings travel with the file and its backups. They do not change recorded amounts or dates.

| Setting | What it controls |
| --- | --- |
| Date format | Year first (`2027-03-24`), day first (`24/03/2027`) or month first (`03/24/2027`) in date fields and the register. ISO dates also work in date fields. |
| Number format | Choose `1,234.56` or `1.234,56` for amounts. The currency code distinguishes dollars across countries. |
| Week starts on | Monday or Sunday in date pickers, the monthly calendar and register week filters. This leaves pay cycles and recurring bills unchanged. |

The interface is in English. Exports and some detailed reports use ISO dates or a decimal point. Older files default to ISO dates, a decimal point and Monday until you choose different settings.

### Statement dates and numbers

Prefer ISO dates in CSV. Check the mapper’s statement date order. Check ambiguous dates such as `03/04/2027` in the preview. QIF has its own date-order choice. With **Decimal comma**, a semicolon separates fields without splitting an amount in two. For example, the following statement works in a EUR file with day-first dates and a decimal comma.

```csv
Date;Unique Id;Payee;Amount;Currency
24/03/2027;practice-01;Station Cafe;-5,25;EUR
```

## Set up your own household

Create a separate file. You can put several accounts in the same file. Start with the balance immediately before the first transaction you intend to enter. Use a negative opening balance for a debt. After **Finish**, choose **Income and bills** to add a recurring deposit or payment, **Set up budget** for targets, or **Skip**. A new file has a zero reserve. Without a payday schedule or history, the bill checklist uses your budget period.

- **Enter by hand** · Leave the statement field blank, finish setup and select your account. Use **Ctrl+N** for a transaction and **Ctrl+T** for a transfer between accounts.
- **Import a statement** · Choose OFX, QFX, QIF or CSV. For CSV, use the [practice file](../examples/Example%20statement.csv) as a template. Use a distinct, stable ID per entry. Record payments as negative values and receipts as positive values. Check dates, duplicate warnings and the closing balance before finishing.
- **Add another account** · Use **Banking → Account setup wizard**. Select **Investing → Add investment** to track an investment. **Record value** adds a dated observation. It does not create a cash transaction.
- **Review spending** · Choose **Planning** to compare targets and posted spending. Use the account register for corrections. Check balances and forecasts against your own records.
- **Adjust the register** · Use **View → Register layout** to change mouse wheel speed. The default is one row per click.

## Protect your records and update safely

**File → Back up money file** creates a `.mwbackup`. Store it privately and try **Restore backup as copy** to a new filename. Open the copy and check balances. Keep the original until you're satisfied.

Moneywork saves entries locally as you work. Money files, backups, exports and any attached evidence can contain sensitive details. They are unencrypted. Desktop preferences are stored under `%LOCALAPPDATA%\Moneywork Community`. Your Windows account and any backup or sync services you choose control access to those files.

To upgrade, make a backup, close Moneywork and extract the next release to a fresh folder. Hold Shift at launch and open a copy of your money file first. If you go back to an earlier version, use a backup created by that version. To remove the portable app, close it and remove its program folder after checking where your money files are stored.

## If something goes wrong

- **Missing engine** · Extract the complete archive again and check that both programs are together.
- **Statement doesn't balance** · Check the opening date, signs, duplicate entries and which rows are included. Cancel the import if the difference is unexplained.
- **Document capture** · Image recognition uses installed Windows OCR languages. PDF capture also needs an installed `pdftoppm.exe`. You can paste text or select an image instead.
- **Reminders** · The portable ZIP shows reminders in Moneywork. Windows desktop notification scheduling is unavailable in this build.

To [report a problem](https://github.com/gregorymohacsi/moneywork/issues), include your Windows version, Moneywork version and steps using the fictional household. Never attach a real statement, database, backup or screenshot of your finances.
