# Getting started with Moneywork

## Download and open

Use a 64-bit Windows PC with .NET Framework 4.8. Download the Windows x64 ZIP from [Releases](https://github.com/gregorymohacsi/moneywork/releases/latest). GitHub also lists source archives for developers.

The app is unsigned. To check a downloaded file, open PowerShell in its folder and run this command, replacing the filename if you downloaded a different version.

```powershell
Get-FileHash -Algorithm SHA256 .\Moneywork-v0.1.0-windows-x64.zip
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

1. Choose **File → New money file** or **Create a new money file** at startup. Save it as `Practice.sqlite` outside the extracted app folder.
2. Name the account **Practice** and choose **Everyday**. Enter **2027-01-01** as the opening date and **500.00** as the opening balance. Leave the institution empty.
3. Choose **Next → Browse**, select `Example statement.csv` beside the two programs, then choose **Next**.
4. Check all five entries. The example has $1,250 of income and $150 of payments. Enter **1600.00** under **Statement closing** and check for a zero difference.
5. Choose **Finish**. Close and reopen `Practice.sqlite` with **Open an existing money file**. The five entries and $1,600 balance should still be there.

## Set up your own household

Create a separate file. You can put several accounts in the same file. Start with the balance immediately before the first transaction you intend to enter. Use a negative opening balance for a debt.

- **Enter by hand** · Leave the statement field blank, finish setup and select your account. Use **Ctrl+N** for a transaction and **Ctrl+T** for a transfer between accounts.
- **Import a statement** · Choose OFX, QFX, QIF or CSV. For CSV, use the [practice file](../examples/Example%20statement.csv) as a template. Use a distinct, stable ID per entry. Record payments as negative values and receipts as positive values. Check dates, duplicate warnings and the closing balance before finishing.
- **Add another account** · Use **Banking → Account setup wizard**. Select **Investing → Add investment** to track an investment. **Record value** adds a dated observation. It does not create a cash transaction.
- **Review spending** · Choose **Planning** to compare targets and posted spending. Use the account register for corrections. Check balances and forecasts against your own records.
- **Adjust the register** · Use **View → Register layout** to change mouse wheel speed. The default is one row per click.

## Protect your records and update safely

**File → Back up money file** creates a `.mwbackup`. Store it privately and try **Restore backup as copy** to a new filename. Open the copy and check balances. Keep the original until you're satisfied.

Moneywork saves entries locally as you work. Money files, backups, exports and any attached evidence can contain sensitive details. They are unencrypted. Desktop preferences are stored under `%LOCALAPPDATA%\Moneywork Community`. Your Windows account and any backup or sync services you choose control access to those files.

To upgrade, make a backup, close Moneywork and extract the next release to a fresh folder. Open a copy of your money file first. If you go back to an earlier version, use a backup created by that version. To remove the portable app, close it and remove its program folder after checking where your money files are stored.

## If something goes wrong

- **Missing engine** · Extract the complete archive again and check that both programs are together.
- **Statement doesn't balance** · Check the opening date, signs, duplicate entries and which rows are included. Cancel the import if the difference is unexplained.
- **Document capture** · Image recognition uses installed Windows OCR languages. PDF capture also needs an installed `pdftoppm.exe`. You can paste text or select an image instead.
- **Reminders** · The portable ZIP shows reminders in Moneywork. Windows desktop notification scheduling is unavailable in this build.

To [report a problem](https://github.com/gregorymohacsi/moneywork/issues), include your Windows version, Moneywork version and steps using the fictional household. Never attach a real statement, database, backup or screenshot of your finances.
