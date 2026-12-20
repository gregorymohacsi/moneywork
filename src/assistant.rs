pub(crate) mod audit;
pub(crate) mod screen;
mod everyday;
use super::{Entry, Preview, Result, cents, date, entry};
use crate::import_review::{self, Decision};
use rusqlite::{Connection, OpenFlags, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use std::collections::HashSet;
use std::io::{self, Read};

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS account_revisions(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),rev INTEGER NOT NULL);
        CREATE TRIGGER IF NOT EXISTS posting_insert AFTER INSERT ON entries BEGIN INSERT INTO account_revisions VALUES(new.account_id,1) ON CONFLICT(account_id) DO UPDATE SET rev=rev+1; END;
        CREATE TRIGGER IF NOT EXISTS posting_update AFTER UPDATE ON entries BEGIN INSERT INTO account_revisions VALUES(new.account_id,1) ON CONFLICT(account_id) DO UPDATE SET rev=rev+1; END;
        CREATE TRIGGER IF NOT EXISTS posting_delete AFTER DELETE ON entries BEGIN INSERT INTO account_revisions VALUES(old.account_id,1) ON CONFLICT(account_id) DO UPDATE SET rev=rev+1; END;
        CREATE TABLE IF NOT EXISTS assistant_drafts(token TEXT PRIMARY KEY DEFAULT(lower(hex(randomblob(16)))),account_id INTEGER NOT NULL REFERENCES accounts(id),rev INTEGER NOT NULL,payload TEXT NOT NULL,selection TEXT,result TEXT);")?;
    Ok(())
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Request {
    version: u32,
    #[serde(default)]
    account_id: i64,
    action: Action,
}
#[derive(Deserialize)]
#[serde(tag = "type", rename_all = "snake_case", deny_unknown_fields)]
enum Action {
    PreviewBankScreen { screen: screen::Screen },
    SaveBankScreen { screen: screen::Screen, stamp: String, confirm_links: bool, approve: bool },
    BankHolds { as_of: String },
    SpendingOutlook(everyday::Scope),
    LedgerCheck {},
    VerifyRegisterUpdate(Box<audit::Verification>),
    Categories {},
    CalendarRange(crate::calendar_range::Scope),
    BudgetBasis { date: String, anchor_day: Option<u32> },
    SetBudgetBasis { anchor_day: u32, expected_day: u32, approve: bool },
    CompareBudgets(crate::compare_budgets::Request),
    YearReview(crate::year_review::Request),
    ChangeYearPlan(crate::year_plans::Change),
    PreviewSalaryVersions(crate::year_pay::Start),
    SaveSalaryVersions{review:Box<crate::year_pay::Pair>,approve:bool},
    PreviewSalaryEdit(crate::year_pay::Update),
    SaveSalaryEdit{review:Box<crate::year_pay::EditReview>,approve:bool},
    PreviewYearBackfill(crate::budget_history::backfill::Input),
    SaveYearBackfill {review:Box<crate::budget_history::backfill::Review>,approve:bool},
    ClassifyTransfer(crate::transfer_review::Classification),
    CorrectReviewGroup(crate::year_review::Correction),
    BudgetCheck(crate::budget_check::Request),
    BudgetYear(crate::budget_year::Request),
    BudgetHistory {
        before: Option<i64>,
    },
    BillPostingReview(crate::bill_posting::Key),
    BillCheck { as_of: String },
    UpdateBillCheck(crate::bill_check::Update),
    ConfirmBillPosting { review: Box<crate::bill_posting::Review>, entry_id:i64, approve:bool, accept_change:bool },
    CategoryYear(crate::budget_history::category_year::Scope),
    SaveCategoryYear {
        review: Box<crate::budget_history::category_year::Review>,
        edits: Vec<crate::budget_history::category_year::Update>,
        approve: bool,
    },
    PreviewBudgetSetup(crate::budget_history::starter::Input),
    SaveBudgetSetup { review: Box<crate::budget_history::starter::Review>, rows: Vec<usize>, approve: bool },
    PreviewBudgetRate(crate::budget_rates::Request),
    PreviewBudgetMove(crate::budget_history::MoveRequest),
    BudgetPlans {
        month: String,
    },
    BudgetPlanView {
        anchor_day: Option<u32>,
        detail: Option<crate::budget_targets::Detail>,
        #[serde(default)]
        include_history_revision: bool,
        month: String,
        as_of: String,
        buffer: String,
        #[serde(default)]
        scenario_id: i64,
        #[serde(default)]
        plan_id: i64,
    },
    EditBudgetPlan {
        anchor_day: Option<u32>,
        month: String,
        edit: crate::budget_plan::Edit,
        approve: bool,
        expected_history: Option<i64>,
    },
    Capabilities,
    Accounts {
        through: String,
    },
    AccountInstitution,
    PreviewInstitution { institution: String },
    SaveInstitution { reviewed: crate::institutions::Review, approve: bool },
    AssetBook { through:String },
    PreviewAssetChange { change:crate::assets::Change },
    SaveAssetChange { reviewed:Box<crate::assets::Review>, approve:bool },
    AccountValues { through: String },
    PreviewAccountValue(crate::valuation::Input),
    SaveAccountValue {
        reviewed: Box<crate::valuation::Review>,
        approve: bool,
    },
    ReserveBook { as_of: String, due: Option<String> },
    PreviewReserve(crate::reserves::Input),
    SaveReserve { reviewed: Box<crate::reserves::Review>, approve: bool },
    SavingsGoal(crate::savings_goal::Request),
    IncomeSpending(crate::mix::Request),
    IncomeSchedules,
    CashProjection(crate::cashflow::Scope),
    SpendingReport(crate::spending::Scope),
    ForecastPreview {
        as_of: String,
        through: String,
        #[serde(default)]
        scenario_id: i64,
    },
    SaveForecast {
        reviewed: Box<crate::forecast_history::Snapshot>,
        approve: bool,
    },
    ForecastSnapshots,
    ForecastVsActual {
        snapshot_id: i64,
        from: Option<String>,
        through: Option<String>,
    },
    HouseholdReport {
        month: String,
        through: String,
    },
    StatementHistory,
    StatementInbox,
    AcknowledgeGap { gap:crate::export_windows::Span, approve:bool },
    SaveStatementCoverage { input:import_review::FileInput, span:crate::export_windows::Span, revision:i64, approve:bool },
    WeeklyReview {
        as_of: String,
    },
    ReconciliationPeriod {
        end: Option<String>,
    },
    DraftReconciliation(crate::reconcile::Closing),
    StatementBatch {
        batch_id: i64,
    },
    ReviewStatementRows {
        batch_id: i64,
        entry_ids: Vec<i64>,
        revision: i64,
        approve: bool,
    },
    DraftTransfer {
        destination_id: i64,
        date: String,
        received_date: String,
        amount: String,
    },
    DraftCreditLimit {
        date: String,
        amount: String,
    },
    Payday {
        as_of: String,
        payday: String,
        buffer: String,
        #[serde(default)]
        scenario_id: i64,
    },
    Outlook {
        #[serde(default)]
        changes: Vec<crate::budget::Adjustment>,
        month: String,
        as_of: String,
        buffer: String,
        #[serde(default)]
        scenario_id: i64,
    },
    UpcomingBills {
        today: String,
    },
    PreviewBillReminder(crate::reminders::Change),
    SaveBillReminder {
        reviewed: Box<crate::reminders::Preview>,
        approve: bool,
    },
    BillsDue {
        from: String,
        through: String,
    },
    ScenarioOptions,
    CompareScenarios(crate::what_if::Scope),
    CreateScenario {
        name: String,
        approve: bool,
    },
    SaveScenarioMove {
        reviewed: Box<crate::what_if::Comparison>,
        approve: bool,
    },
    ExtractReceipt {
        text: String,
    },
    ReceiptMatches {
        date: String,
        total: String,
    },
    DraftReceipt {
        reviewed: crate::receipt::Reviewed,
        #[serde(default)]
        distinct_payment: bool,
    },
    AttachEvidence {
        entry_id: i64,
        text: String,
        approve: bool,
    },
    ReadEvidence {
        entry_id: i64,
    },
    Query(RegisterQuery),
    PreviewTransaction(ManualTransaction),
    DraftTransaction(ManualTransaction),
    AsbStatus,
    PreviewBankImport {
        statement: crate::bank::Statement,
    },
    CommitBankImport {
        statement: crate::bank::Statement,
        review: serde_json::Value,
        decisions: Vec<crate::bank::Decision>,
        approve: bool,
    },
    TransactionRules,
    PreviewRule {rule:crate::rules::Rule},
    SaveRule {revision:String,rule:Option<crate::rules::Rule>,settings:Option<crate::rules::Settings>,approve:bool},
    ApplyRule {rule_id:i64,stamp:String,entry_ids:Vec<i64>,approve:bool},
    UndoRule {history_ids:Vec<i64>,approve:bool},
    ResolveFlags {entry_ids:Vec<i64>,revision:i64,approve:bool},
    SaveClearance {end:String,entry_ids:Vec<i64>,stamp:String,approve:bool},
    Clearance {end:String,entry_ids:Vec<i64>,closing:String},
    InspectCsv { text:String, layout:Option<crate::csv_mapping::Layout> },
    PreviewCsv { text:String, csv_mapping:crate::csv_mapping::Mapping },
    PreviewImport(import_review::FileInput),
    DraftImport {
        csv_mapping: Option<crate::csv_mapping::Mapping>,
        fingerprint: Option<String>,
        #[serde(default)]
        source_name: String,
        #[serde(default)]
        expected_revision: Option<i64>,
        format: String,
        text: String,
        #[serde(default)]
        date_order: Option<String>,
    },
    Commit {
        token: String,
        rows: Vec<usize>,
        approve: bool,
        #[serde(default)]
        confirm_duplicates: bool,
        #[serde(default)]
        decisions: Vec<Decision>,
        #[serde(default)]
        apply_suggestions: bool,
        #[serde(default)]
        categories: std::collections::BTreeMap<String, String>,
        #[serde(default)]
        remember_payees: Vec<usize>,
    },
}
#[derive(Serialize)]
#[serde(tag = "type", rename_all = "snake_case")]
enum Response {
    BankScreenPreview { review: serde_json::Value },
    BankScreenSaved { result: serde_json::Value },
    BankHolds { holds: serde_json::Value },
    SpendingOutlook { outlook: serde_json::Value },
    LedgerCheck { check: serde_json::Value },
    RegisterUpdateVerified { verification: serde_json::Value },
    Categories { catalog: serde_json::Value },
    AsbStatus { status: serde_json::Value },
    CsvColumns { columns: serde_json::Value },
    CsvPreview { preview: serde_json::Value },
    ImportPreview { review: serde_json::Value },
    BankPreview { review: Box<crate::bank::Review> },
    BankCommitted { result: serde_json::Value },
    CalendarRange {
        calendar: Box<crate::calendar_range::Calendar>,
    },
    BudgetBasis { basis: crate::budget_period::Basis },
    BillPostingReview { review: Box<crate::bill_posting::Review> },
    BillCheck { check: serde_json::Value },
    BillPostingConfirmed { result:serde_json::Value },
    BudgetBasisSaved { anchor_day: u32 },
    CategoryYear { review: Box<crate::budget_history::category_year::Review> },
    CategoryYearSaved { result: serde_json::Value },
    BudgetSetupPreview { review: Box<crate::budget_history::starter::Review> },
    BudgetSetupSaved { result: serde_json::Value },
    BudgetComparison { comparison: crate::compare_budgets::Report },
    YearReview { review:serde_json::Value },
    YearBackfillPreview {review:Box<crate::budget_history::backfill::Review>},
    YearBackfillSaved {result:serde_json::Value},
    YearPlanChanged {result:serde_json::Value},
    SalaryVersionsPreview {review:Box<crate::year_pay::Pair>},
    SalaryEditPreview {review:Box<crate::year_pay::EditReview>},
    SalarySaved {result:serde_json::Value},
    GroupCorrected { result:serde_json::Value },
    BudgetCheck { check:crate::budget_check::Check },
    BudgetYear {
        sheet: crate::budget_year::Sheet,
    },
    BudgetHistory {
        history: serde_json::Value,
    },
    BudgetRatePreview {
        review: Box<crate::budget_rates::Review>,
    },
    BudgetMovePreview {
        review: crate::budget_history::MoveReview,
    },
    BudgetPlans {
        plans: serde_json::Value,
    },
    BudgetPlanView {
        workspace: serde_json::Value,
    },
    BudgetPlanSaved {
        plan: serde_json::Value,
    },
    Capabilities {
        version: u32,
        currency: &'static str,
        actions: serde_json::Value,
    },
    Household {
        position: serde_json::Value,
    },
    CashProjection { projection: serde_json::Value },
    ForecastPreview {
        snapshot: crate::forecast_history::Snapshot,
    },
    ScenarioComparison {
        comparison: Box<crate::what_if::Comparison>,
    },
    ScenarioSaved {
        scenario_id: i64,
    },
    ForecastSaved {
        snapshot_id: i64,
    },
    ForecastSnapshots {
        earliest_as_of: String,
        snapshots: Vec<crate::forecast_history::Summary>,
    },
    ForecastVsActual {
        report: Box<crate::forecast_history::Report>,
    },
    AccountInstitution { details: crate::institutions::Details },
    InstitutionPreview { review: crate::institutions::Review },
    InstitutionSaved { details: crate::institutions::Details },
    AssetBook { book:serde_json::Value },
    AssetPreview { review:Box<crate::assets::Review> },
    AssetSaved { result:serde_json::Value },
    AccountValues { values: Box<crate::valuation::History> },
    AccountValuePreview { review: Box<crate::valuation::Review> },
    AccountValueSaved { value_id: i64 },
    ReserveBook { book: serde_json::Value },
    ReservePreview { review: Box<crate::reserves::Review> },
    ReserveSaved { revision: i64 },
    SavingsGoal {
        goal: Box<crate::savings_goal::Preview>,
    },
    IncomeSpending {
        mix: Box<crate::mix::Mix>,
    },
    IncomeSchedules {
        schedules: Vec<crate::schedule::Schedule>,
    },
    SpendingReport {
        report: crate::spending::Report,
    },
    Report {
        report: serde_json::Value,
    },
    Period {
        period: serde_json::Value,
    },
    WeeklyReview {
        review: crate::weekly_review::Report,
    },
    Coverage { coverage:serde_json::Value },
    Inbox {
        inbox: serde_json::Value,
    },
    Batch {
        batch: serde_json::Value,
    },
    ReviewResult {
        result: serde_json::Value,
    },
    Statements {
        statements: serde_json::Value,
    },
    OperationDraft {
        token: String,
        review: serde_json::Value,
    },
    Payday {
        estimate: serde_json::Value,
    },
    Outlook {
        outlook: serde_json::Value,
    },
    UpcomingBills {
        plan: crate::reminders::Plan,
    },
    BillReminderPreview {
        reviewed: Box<crate::reminders::Preview>,
    },
    Bills {
        events: serde_json::Value,
    },
    Scenarios {
        variants: serde_json::Value,
    },
    Receipt {
        fields: crate::receipt::Extracted,
    },
    Matches {
        rows: Vec<crate::receipt::Match>,
    },
    Attached {
        evidence_id: i64,
    },
    Evidence {
        documents: Vec<String>,
    },
    TransactionPreview { revision: i64, rows: Vec<Preview> },
    Register {
        revision: i64,
        account: String,
        opening_cents: i64,
        closing_cents: i64,
        rows: Vec<Posting>,
        next_after_id: Option<i64>,
    },
    Draft {
        token: String,
        rows: Vec<Preview>,
    },
    Committed {
        entry_ids: Vec<i64>,
    },
}
#[derive(Serialize)]
struct Posting {
    #[serde(skip_serializing_if = "Option::is_none")]
    transfer_peer_id: Option<i64>,
    has_bank_id: bool,
    imported: bool,
    needs_review: bool,
    statement_reviewed: Option<bool>,
    cleared_through: Option<String>,
    bank_cleared:bool,
    flagged:bool,
    tags:String,
    match_kind:Option<String>,
    memo: String,
    status: String,
    id: i64,
    date: String,
    payee: String,
    category: String,
    cents: i64,
    kind: String,
}
pub(crate) fn revision(c: &Connection, id: i64) -> Result<i64> {
    Ok(c.query_row(
        "SELECT COALESCE((SELECT rev FROM account_revisions WHERE account_id=?1),0)",
        [id],
        |r| r.get(0),
    )?)
}
#[derive(Deserialize, Default)]
#[serde(rename_all = "snake_case")]
enum RegisterStatus {
    #[default]
    All,
    Cleared,
    Outstanding,
    Review,
    Transfer,
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct RegisterQuery {
    start: String,
    end: String,
    #[serde(default)]
    after_id: i64,
    #[serde(default)]
    search: String,
    payee: Option<String>,
    #[serde(default)]
    category: String,
    #[serde(default)]
    status: RegisterStatus,
}

// The desktop gets this same key on each register row, so a selection can
// be applied locally without a process launch or a different case mapping.
pub(crate) fn payee_key(value: &str) -> String {
    value.trim().to_lowercase()
}

fn query(c: &Connection, id: i64, scope: RegisterQuery) -> Result<Response> {
    let (start, end, after) = (scope.start.as_str(), scope.end.as_str(), scope.after_id);
    let payee = scope.payee.as_deref().map(payee_key);
    if payee.as_deref() == Some("") {
        return Err("Choose a payee or omit the payee filter.".into());
    }
    let search = scope.search.trim().to_lowercase();
    if date(start)? > date(end)? || after < 0 {
        return Err("Invalid query bounds.".into());
    }
    let (name, opening_day, opening): (String, String, i64) = c.query_row(
        "SELECT name,opening_date,opening_cents FROM accounts WHERE id=?1",
        [id],
        |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
    )?;
    if start < opening_day.as_str() {
        return Err("Start predates this account.".into());
    }
    let (prior,through):(i64,i64)=c.query_row("SELECT COALESCE(SUM(CASE WHEN date<?2 THEN cents ELSE 0 END),0),COALESCE(SUM(cents),0) FROM entries WHERE account_id=?1 AND date<=?3",params![id,start,end],|r|Ok((r.get(0)?,r.get(1)?)))?;
    let status = match scope.status {
        RegisterStatus::All => "",
        RegisterStatus::Cleared => "cleared",
        RegisterStatus::Outstanding => "outstanding",
        RegisterStatus::Review => "review",
        RegisterStatus::Transfer => "transfer",
    };
    let marks=if crate::rules::installed(c)?{
        "SELECT e.id,coalesce(t.tags,'') AS tags,coalesce(t.flag,0) AS flagged,s.kind AS match_kind,b.entry_id IS NOT NULL AS bank_cleared
        FROM entries e LEFT JOIN transaction_marks t ON t.entry_id=e.id LEFT JOIN statement_matches s ON s.entry_id=e.id
        LEFT JOIN bank_clearance b ON b.entry_id=e.id"
    }else{"SELECT id,'' AS tags,0 AS flagged,NULL AS match_kind,0 AS bank_cleared FROM entries"};
    let mut q=c.prepare(&format!("WITH source AS ({}), marks AS ({marks}), postings AS (
      SELECT e.*, cl.entry_id IS NOT NULL OR m.bank_cleared AS cleared, (e.transfer_ref IS NOT NULL OR e.kind='transfer') AS paired,
             pending_review OR unclassified OR m.flagged AS review,m.tags,m.flagged,m.match_kind,m.bank_cleared
      FROM source e JOIN marks m ON m.id=e.id LEFT JOIN cleared cl ON cl.entry_id=e.id WHERE e.account_id=?1 AND date BETWEEN ?2 AND ?3 AND e.id>?4)
      SELECT id,date,payee,display_category,cents,display_kind,memo,CASE WHEN cleared THEN 'cleared' WHEN review THEN 'review' WHEN paired THEN 'transfer' ELSE 'outstanding' END,
      statement_reviewed,(SELECT s.end FROM cleared cl JOIN statements s ON s.id=cl.statement_id WHERE cl.entry_id=p.id),review,tags,flagged,match_kind,bank_cleared,source_id IS NOT NULL,transfer_ref
      FROM postings p WHERE (?5='' OR display_category=?5 COLLATE NOCASE OR EXISTS(SELECT 1 FROM entry_splits x WHERE x.entry_id=p.id AND x.category=?5 COLLATE NOCASE))
      AND (?6='' OR (?6='cleared' AND cleared) OR (?6='outstanding' AND NOT cleared) OR (?6='transfer' AND paired) OR (?6='review' AND review)) ORDER BY id", crate::inbox::REVIEW_POSTINGS))?;
    let mut rows = q
        .query_map(
            params![id, start, end, after, scope.category.trim(), status],
            |r| {
                // SQLite's built-in lower() misses macrons. Filter before
                // pagination, stopping at 201 matching postings, not 201 candidates.
                if let Some(key) = &payee
                    && payee_key(r.get_ref(2)?.as_str()?) != *key
                {
                    return Ok(None);
                }
                if !search.is_empty() {
                    let mut found = false;
                    for column in [2, 6, 3, 1, 11] {
                        if r.get_ref(column)?
                            .as_str()?
                            .to_lowercase()
                            .contains(&search)
                        {
                            found = true;
                            break;
                        }
                    }
                    if !found {
                        return Ok(None);
                    }
                }
                Ok(Some(Posting {
                    transfer_peer_id: r.get(16)?,
                    has_bank_id: r.get(15)?,
                    imported: r.get::<_, Option<bool>>(8)?.is_some(),
                    id: r.get(0)?,
                    date: r.get(1)?,
                    payee: r.get(2)?,
                    category: r.get(3)?,
                    cents: r.get(4)?,
                    kind: r.get(5)?,
                    memo: r.get(6)?,
                    status: r.get(7)?,
                    statement_reviewed: r.get(8)?,
                    cleared_through: r.get(9)?,
                    needs_review: r.get(10)?,
                    tags:r.get(11)?, flagged:r.get(12)?, match_kind:r.get(13)?, bank_cleared:r.get(14)?,
                }))
            },
        )?
        .filter_map(|row| row.transpose())
        .take(201)
        .collect::<rusqlite::Result<Vec<_>>>()?;
    let more = if rows.len() > 200 {
        rows.pop();
        rows.last().map(|r| r.id)
    } else {
        None
    };
    Ok(Response::Register {
        revision: revision(c, id)?,
        account: name,
        opening_cents: opening.checked_add(prior).ok_or("Balance overflow")?,
        closing_cents: opening.checked_add(through).ok_or("Balance overflow")?,
        rows,
        next_after_id: more,
    })
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct ManualTransaction {
    #[serde(default)]
    memo: String,
    date: String,
    payee: String,
    amount: String,
    category: String,
    expected_revision: Option<i64>,
}
impl ManualTransaction {
    fn entry(self, c: &Connection, id: i64) -> Result<Entry> {
        let cents = cents(&self.amount)?;
        if cents == 0 {
            return Err("Enter a nonzero payment or deposit.".into());
        }
        if crate::transfer_review::transfer_label(&self.category) {
            return Err("Use a transfer draft or review an imported debit.".into());
        }
        if let Some(expected) = self.expected_revision {
            if expected != revision(c, id)? {
                return Err("Register changed. Prepare a fresh draft.".into());
            }
        }
        Ok(Entry {
            date: self.date,
            payee: self.payee.trim().into(),
            cents,
            category: self.category.trim().into(),
            memo: self.memo,
            bank_type: None,
            source_id: None,
            kind: "manual".into(),
        })
    }
}
fn reviewed_rows(c: &Connection, id: i64, entries: &[Entry]) -> Result<Vec<Preview>> {
    let opening: String =
        c.query_row("SELECT opening_date FROM accounts WHERE id=?1", [id], |r| {
            r.get(0)
        })?;
    if entries.is_empty() {
        return Err("No transactions to review.".into());
    }
    for e in entries {
        date(&e.date)?;
        if (e.date < opening && e.kind != "unreviewed")
            || e.payee.trim().is_empty()
            || e.category.trim().is_empty()
        {
            return Err("Review date, payee and category.".into());
        }
    }
    import_review::rows(c, id, entries)
}
fn draft(c: &Connection, id: i64, entries: Vec<Entry>) -> Result<Response> {
    let rows = reviewed_rows(c, id, &entries)?;
    let token = c.query_row(
        "INSERT INTO assistant_drafts(account_id,rev,payload) VALUES(?1,?2,?3) RETURNING token",
        params![id, revision(c, id)?, serde_json::to_string(&rows)?],
        |r| r.get(0),
    )?;
    Ok(Response::Draft { token, rows })
}
#[derive(Deserialize, Serialize)]
#[serde(tag = "operation", rename_all = "snake_case")]
enum ReviewedOperation {
    Reconcile(crate::reconcile::Closing),
    Transfer {
        destination_id: i64,
        date: String,
        received_date: String,
        amount: String,
        destination_revision: i64,
    },
    CreditLimit {
        date: String,
        amount: String,
    },
}
impl ReviewedOperation {
    fn review(&self, c: &Connection, id: i64) -> Result<serde_json::Value> {
        match self {
            Self::Reconcile(close) => close.review(c, id),
            Self::Transfer {
                destination_id,
                date,
                received_date,
                amount,
                destination_revision,
            } => {
                if revision(c, *destination_id)? != *destination_revision {
                    return Err("Destination changed. Prepare a new transfer.".into());
                }
                super::transfer_effects(c, id, *destination_id, cents(amount)?, date, received_date)
            }
            Self::CreditLimit { date, amount } => {
                crate::position::limit_review(c, id, date, cents(amount)?)
            }
        }
    }
    fn post(&self, c: &Connection, id: i64) -> Result<Vec<i64>> {
        match self {
            Self::Reconcile(close) => {
                close.finish(c, id)?;
                Ok(Vec::new())
            }
            Self::Transfer {
                destination_id,
                date,
                received_date,
                amount,
                ..
            } => {
                let (a, b) = super::post_transfer(
                    c,
                    &serde_json::json!({"from":id,"to":destination_id,"date":date,"to_date":received_date,"amount":amount}),
                )?;
                Ok(vec![a, b])
            }
            Self::CreditLimit { date, amount } => {
                crate::position::save_limit(c, id, date, cents(amount)?)?;
                Ok(Vec::new())
            }
        }
    }
}
fn operation_draft(c: &Connection, id: i64, operation: ReviewedOperation) -> Result<Response> {
    let review = operation.review(c, id)?;

    // Object envelope distinguishes this payload from legacy arrays of posting previews.
    let encoded = serde_json::json!({"reviewed_operation":[operation,&review]}).to_string();
    let token = c.query_row(
        "INSERT INTO assistant_drafts(account_id,rev,payload) VALUES(?1,?2,?3) RETURNING token",
        params![id, revision(c, id)?, encoded],
        |r| r.get(0),
    )?;
    Ok(Response::OperationDraft { token, review })
}
fn commit(
    c: &Connection,
    id: i64,
    token: &str,
    mut indices: Vec<usize>,
    approve: bool,
    duplicates: bool,
    mut decisions: Vec<Decision>,
    suggestions: bool,
    categories: std::collections::BTreeMap<String, String>,
    mut remember_payees: Vec<usize>,
) -> Result<Response> {
    if !approve || indices.is_empty() {
        return Err("Explicit approval and selected rows are required.".into());
    }
    indices.sort_unstable();
    if indices.iter().collect::<HashSet<_>>().len() != indices.len() {
        return Err("Repeated row index.".into());
    }
    if categories
        .keys()
        .any(|key| !indices.iter().any(|i| i.to_string() == *key))
    {
        return Err("Category override is outside the selected rows.".into());
    }
    decisions.sort_by_key(Decision::index);
    remember_payees.sort_unstable();
    if remember_payees.iter().any(|i|indices.binary_search(i).is_err()){
        return Err("A remembered payee must be explicitly selected.".into());
    }
    let selected = if !remember_payees.is_empty() {
        serde_json::to_string(&serde_json::json!({
            "rows":indices,"decisions":decisions,"categories":categories,
            "apply_suggestions":suggestions,"confirm_duplicates":duplicates,"remember_payees":remember_payees
        }))?
    } else if !decisions.is_empty() {
        serde_json::to_string(&serde_json::json!({
            "rows":indices, "decisions":decisions, "categories":categories,
            "apply_suggestions":suggestions,"confirm_duplicates":duplicates
        }))?
    } else if !categories.is_empty() {
        serde_json::to_string(
            &serde_json::json!({"rows":indices,"categories":categories,"apply_suggestions":suggestions}),
        )?
    } else if suggestions {
        serde_json::to_string(&serde_json::json!({"rows":indices,"apply_suggestions":true}))?
    } else {
        serde_json::to_string(&indices)?
    };
    let (rev,payload,prior,result):(i64,String,Option<String>,Option<String>)=c.query_row("SELECT rev,payload,selection,result FROM assistant_drafts WHERE token=?1 AND account_id=?2",params![token,id],|r|Ok((r.get(0)?,r.get(1)?,r.get(2)?,r.get(3)?))).optional()?.ok_or("Unknown draft for this account.")?;
    if let Some(result) = result {
        if prior.as_deref() != Some(selected.as_str()) {
            return Err("Draft already committed with a different selection.".into());
        }
        return Ok(Response::Committed {
            entry_ids: serde_json::from_str(&result)?,
        });
    }
    if rev != revision(c, id)? {
        return Err("Register changed. Prepare a fresh draft.".into());
    }
    if payload.starts_with('{') {
        if !remember_payees.is_empty() || indices != [0] || suggestions || duplicates || !categories.is_empty() || !decisions.is_empty() {
            return Err("Select the complete reviewed operation.".into());
        }
        let envelope: serde_json::Value = serde_json::from_str(&payload)?;
        let (op, review): (ReviewedOperation, serde_json::Value) =
            serde_json::from_value(envelope["reviewed_operation"].clone())?;
        if op.review(c, id)? != review {
            return Err("Preview changed. Prepare a fresh draft.".into());
        }
        let ids = op.post(c, id)?;
        c.execute("UPDATE assistant_drafts SET payload='[]',selection=?1,result=?2 WHERE token=?3 AND account_id=?4",params![selected,serde_json::to_string(&ids)?,token,id])?;
        return Ok(Response::Committed { entry_ids: ids });
    }
    let rows: Vec<Preview> = serde_json::from_str(&payload)?;
    let file_import = rows.iter().any(|r| r.entry.kind=="unreviewed");
    if file_import {
        if duplicates { return Err("File imports require individual decisions.".into()); }
        import_review::validate(c,id,&rows,&indices,&decisions)?;
        crate::merchant::remember(c,id,&rows,&remember_payees,&categories)?;
    } else if !decisions.is_empty() || !remember_payees.is_empty() {
        return Err("Comparison decisions require an import draft.".into());
    }
    let mut ids = Vec::new();
    let mut imported = Vec::new();
    let mut posted = Vec::new();
    for i in indices {
        let row = rows.get(i).ok_or("Invalid row index.")?;
        if row.status != "new" && !((file_import || duplicates) && row.status == "possible_duplicate") {
            return Err("Unapproved duplicate or conflicting ID.".into());
        }
        let category = if let Some(category) = categories.get(&i.to_string()) {
            Some(category.as_str())
        } else if suggestions {
            row.suggestion.as_deref()
        } else {
            None
        };
        let saved=if let Some(Decision::Accept{target,..})=decisions.iter().find(|d| d.index()==i) {
            crate::matching::accept(c,id,row,*target,categories.get(&i.to_string()).map(String::as_str))?
        }else{entry(c, id, &crate::payees::reviewed(&row.entry, category)?)?};
        if row.entry.kind == "receipt" {
            c.execute("INSERT INTO receipt_postings(entry_id) VALUES(?1)", [saved])?;
        }
        if row.entry.kind == "unreviewed" {
            imported.push(row.entry.date.as_str());
        }
        posted.push((i, saved));
        ids.push(saved);
    }
    let source: Option<String> = c
        .query_row(
            "SELECT metadata FROM statement_draft_sources WHERE token=?1",
            [token],
            |r| r.get(0),
        )
        .optional()?;
    if let Some(source) = source {
        let metadata = serde_json::from_str::<crate::inbox::Source>(&source)?;
        if metadata.is_ofx() && crate::bank::mapped(c, id)? {
            return Err("The ASB mapping changed. Use preview_bank_import.".into());
        }
        if let Some(batch) = crate::inbox::record(c, id, &metadata, &rows, &posted)? {
            import_review::audit(c,batch,&decisions)?;
            crate::matching::finish(c,id,batch,token,&rows,&decisions)?;
            if !decisions.iter().any(|d| matches!(d,Decision::Accept{..})) {
                crate::import_undo::remember(c,id,batch)?;
            }
        }
        c.execute(
            "DELETE FROM statement_draft_sources WHERE token=?1",
            [token],
        )?;
    } else {
        crate::payday::record_import(c, id, imported.into_iter())?;
    }
    c.execute("UPDATE assistant_drafts SET payload='[]',selection=?1,result=?2 WHERE token=?3 AND account_id=?4",params![selected,serde_json::to_string(&ids)?,token,id])?;
    Ok(Response::Committed { entry_ids: ids })
}
fn execute(c: &mut Connection, req: Request) -> Result<Response> {
    if req.version != 1 {
        return Err("Unsupported API version.".into());
    }
    let id = req.account_id;
    let tx = c.transaction()?;
    if id != 0 && matches!(req.action, Action::Accounts { .. } | Action::HouseholdReport { .. }) {
        return Err("Use household scope for household balances or account_values for one register.".into());
    }
    let household_only = matches!(
        req.action,
        Action::InspectCsv { .. } | Action::PreviewCsv { .. }
        | Action::LedgerCheck {} | Action::VerifyRegisterUpdate(_) | Action::Categories {}
            | Action::AssetBook { .. } | Action::PreviewAssetChange { .. } | Action::SaveAssetChange { .. }
            | Action::BudgetBasis { .. } | Action::SetBudgetBasis { .. }
            | Action::EditBudgetPlan { anchor_day: Some(2..), .. }
            | Action::PreviewSalaryVersions(_) | Action::PreviewSalaryEdit(_) | Action::SaveSalaryVersions{..} | Action::SaveSalaryEdit{..}
            | Action::CompareBudgets(_) | Action::YearReview(_) | Action::ChangeYearPlan(_) | Action::PreviewYearBackfill(_) | Action::SaveYearBackfill{..}
            | Action::BudgetCheck(_)
            | Action::BudgetYear(_)
            | Action::BudgetHistory { .. }
            | Action::CategoryYear(_) | Action::SaveCategoryYear { .. }
            | Action::PreviewBudgetSetup(_) | Action::SaveBudgetSetup { .. }
            | Action::PreviewBudgetRate(_)
            | Action::PreviewBudgetMove(_)
            | Action::EditBudgetPlan {
                edit: crate::budget_plan::Edit::Recurring { .. }
                    | crate::budget_plan::Edit::Move { .. } | crate::budget_plan::Edit::Undo { .. },
                ..
            }
    );
    if household_only && id != 0 {
        return Err("This action requires household scope. Omit account_id.".into());
    }
    if !household_only
        && !matches!(
            req.action,
            Action::Capabilities
                | Action::Accounts { .. }
                | Action::IncomeSpending(_)
                | Action::IncomeSchedules
                | Action::SpendingReport(_)
                | Action::HouseholdReport { .. }
                | Action::BudgetPlans { .. }
                | Action::EditBudgetPlan { .. }
        )
    {
        tx.query_row("SELECT id FROM accounts WHERE id=?1", [id], |_| Ok(()))?;
    }
    let result = match req.action {
        Action::InspectCsv { text, layout } => Response::CsvColumns { columns:crate::csv_mapping::inspect(&tx,&text,layout)? },
        Action::PreviewCsv { text, csv_mapping } => Response::CsvPreview { preview:csv_mapping.preview(&tx,&text)? },
        Action::LedgerCheck {} => Response::LedgerCheck { check: audit::check(&tx)? },
        Action::VerifyRegisterUpdate(input) => Response::RegisterUpdateVerified {
            verification: audit::verify(&tx, *input)?,
        },
        Action::Categories {} => Response::Categories { catalog: crate::categories::catalog(&tx)? },
        Action::CalendarRange(scope) => Response::CalendarRange {
            calendar: Box::new(crate::calendar_range::read(&tx, id, scope)?),
        },
        Action::BudgetBasis {date, anchor_day} => Response::BudgetBasis {
            basis: crate::budget_period::inspect(&tx, &date, anchor_day)?,
        },
        Action::SetBudgetBasis {anchor_day, expected_day, approve} => Response::BudgetBasisSaved {
            anchor_day: crate::budget_period::save(&tx, anchor_day, expected_day, approve)?,
        },
        Action::ClassifyTransfer(change) => Response::GroupCorrected {
            result:crate::transfer_review::classify(&tx,id,change)?,
        },
        Action::CorrectReviewGroup(change) => Response::GroupCorrected {
            result:crate::year_review::correct(&tx,id,change)?,
        },
        Action::PreviewSalaryVersions(input)=>Response::SalaryVersionsPreview{review:Box::new(crate::year_pay::preview(&tx,input)?)},
        Action::PreviewSalaryEdit(input)=>Response::SalaryEditPreview{review:Box::new(crate::year_pay::preview_edit(&tx,input)?)},
        Action::SaveSalaryVersions{review,approve}=>Response::SalarySaved{result:crate::year_pay::save(&tx,*review,approve)?},
        Action::SaveSalaryEdit{review,approve}=>Response::SalarySaved{result:crate::year_pay::save_edit(&tx,*review,approve)?},
        Action::ChangeYearPlan(input)=>Response::YearPlanChanged{result:crate::year_plans::change(&tx,input)?},
        Action::PreviewYearBackfill(input)=>Response::YearBackfillPreview{review:Box::new(crate::budget_history::backfill::preview(&tx,input)?)},
        Action::SaveYearBackfill{review,approve}=>Response::YearBackfillSaved{result:crate::budget_history::backfill::save(&tx,*review,approve)?},
        Action::CompareBudgets(scope) => Response::BudgetComparison {
            comparison: crate::compare_budgets::read(&tx,scope)?,
        },
        Action::YearReview(scope) => Response::YearReview {
            review:crate::year_review::read(&tx,scope)?,
        },
        Action::BudgetCheck(scope) => Response::BudgetCheck {
            check:crate::budget_check::read(&tx,scope)?,
        },
        Action::BudgetYear(scope) => Response::BudgetYear {
            sheet: crate::budget_year::read(&tx, scope)?,
        },
        Action::BudgetHistory { before } => Response::BudgetHistory {
            history: crate::budget_history::list(&tx, before)?,
        },
        Action::PreviewBankScreen { screen } => Response::BankScreenPreview { review: screen::preview(&tx,id,&screen)? },
        Action::SaveBankScreen { screen,stamp,confirm_links,approve } => Response::BankScreenSaved {
            result:screen::save(&tx,id,screen,stamp,confirm_links,approve)? },
        Action::BankHolds { as_of } => Response::BankHolds { holds:screen::holds(&tx,id,&as_of)? },
        Action::SpendingOutlook(scope) => Response::SpendingOutlook { outlook: everyday::read(&tx,id,scope)? },
        Action::BillCheck { as_of } => Response::BillCheck {
            check: crate::bill_check::read(&tx, id, &as_of)?,
        },
        Action::UpdateBillCheck(change) => Response::BillCheck {
            check: crate::bill_check::update(&tx, id, change)?,
        },
        Action::BillPostingReview(key) => Response::BillPostingReview {
            review: Box::new(crate::bill_posting::inspect(&tx,id,key)?),
        },
        Action::ConfirmBillPosting {review,entry_id,approve,accept_change} => Response::BillPostingConfirmed {
            result: crate::bill_posting::confirm(&tx,id,*review,entry_id,approve,accept_change)?,
        },
        Action::CategoryYear(scope) => Response::CategoryYear {
            review: Box::new(crate::budget_history::category_year::read(&tx, scope)?),
        },
        Action::SaveCategoryYear { review, edits, approve } => Response::CategoryYearSaved {
            result: crate::budget_history::category_year::save(&tx, *review, edits, approve)?,
        },
        Action::PreviewBudgetSetup(input) => Response::BudgetSetupPreview {
            review: Box::new(crate::budget_history::starter::preview(&tx,&input)?),
        },
        Action::SaveBudgetSetup {review,rows,approve} => Response::BudgetSetupSaved {
            result: crate::budget_history::starter::save(&tx,*review,rows,approve)?,
        },
        Action::PreviewBudgetRate(req) => Response::BudgetRatePreview {
            review: Box::new(crate::budget_rates::preview(&tx, req)?),
        },
        Action::PreviewBudgetMove(req) => Response::BudgetMovePreview {
            review: crate::budget_history::preview(&tx, req)?,
        },
        Action::BudgetPlans { month } => Response::BudgetPlans {
            plans: crate::budget_plan::list(&tx, &month)?,
        },
        Action::BudgetPlanView {
            anchor_day,
            detail,
            include_history_revision,
            month,
            as_of,
            buffer,
            scenario_id,
            plan_id,
        } => {
            let mut workspace = crate::budget_targets::explain(
                crate::budget::household_plan(
                    &tx,
                    anchor_day.unwrap_or(crate::budget_period::saved(&tx)?),
                    id,
                    &month,
                    &as_of,
                    scenario_id,
                    cents(&buffer)?,
                    plan_id,
                )?,
                detail,
            )?;
            crate::budget_period::mark_unobserved(&mut workspace);
            if include_history_revision {
                workspace["history_revision"] =
                    serde_json::json!(crate::budget_history::revision(&tx)?);
            }
            Response::BudgetPlanView { workspace }
        }
        Action::EditBudgetPlan {
            anchor_day,
            month,
            edit,
            approve,
            expected_history,
        } => Response::BudgetPlanSaved {
            plan: crate::budget_period::edit(&tx, &month, anchor_day, edit, approve, expected_history)?,
        },
        Action::Capabilities => Response::Capabilities {
            version: 1,
            currency: crate::currency::code(&tx)?,
            actions: serde_json::json!({
                "file_reads":["capabilities","inspect_csv","preview_csv","accounts","categories","ledger_check","verify_register_update","asset_book","preview_asset_change","household_report","income_spending","income_schedules","spending_report","budget_basis","budget_plans","budget_check","year_review","compare_budgets","preview_year_backfill","preview_salary_versions","preview_salary_edit","budget_year","budget_history","preview_budget_move","preview_budget_rate","preview_budget_setup","category_year"],
                "snapshot_cli":cfg!(windows).then_some(serde_json::json!({
                    "switch":"--snapshot","assistant_switch":"--assistant --snapshot","version":1,
                    "reads":["inspect_backup","preview_backup","preview_restore"],
                    "approved_writes":["save_backup","restore_copy"],
                    "paths":"launcher_supplied_only"
                })),
                "import_decisions":["keep_new","exclude","accept"],
                "account_reads":["preview_bank_screen","bank_holds","spending_outlook","bill_check","transaction_rules","preview_rule","clearance","preview_transaction","account_institution","preview_institution","preview_import","account_values","preview_account_value","reserve_book","preview_reserve","savings_goal","asb_status","preview_bank_import","calendar_range","compare_scenarios","cash_projection","forecast_preview","forecast_snapshots","forecast_vs_actual","income_spending","income_schedules","spending_report","query","budget_plan_view","outlook","payday","bills_due","upcoming_bills","preview_bill_reminder","scenario_options","statement_history","statement_inbox","weekly_review","bill_posting_review","statement_batch","reconciliation_period","extract_receipt","receipt_matches","read_evidence"],
                "drafts":["draft_transaction","draft_import","draft_reconciliation","draft_receipt","draft_transfer","draft_credit_limit"],
                "approved_writes":["save_bank_screen","update_bill_check","save_asset_change","save_rule","apply_rule","undo_rule","resolve_flags","save_clearance","save_institution","save_reserve","save_account_value","commit_bank_import","create_scenario","save_scenario_move","save_bill_reminder","save_forecast","commit","review_statement_rows","attach_evidence","set_budget_basis","edit_budget_plan","save_budget_setup","save_category_year","confirm_bill_posting","acknowledge_gap","save_statement_coverage","correct_review_group","classify_transfer","save_year_backfill","change_year_plan","save_salary_versions","save_salary_edit"]
            }),
        },
        Action::Accounts { through } => {
            let mut position = crate::position::balances(&tx, &through)?;
            crate::institutions::annotate(&tx, &mut position["balances"])?;
            Response::Household { position }
        }
        Action::AccountInstitution => Response::AccountInstitution {
            details: crate::institutions::read(&tx,id)?,
        },
        Action::PreviewInstitution { institution } => Response::InstitutionPreview {
            review: crate::institutions::preview(&tx,id,&institution)?,
        },
        Action::SaveInstitution { reviewed, approve } => Response::InstitutionSaved {
            details: crate::institutions::save(&tx,id,reviewed,approve)?,
        },
        Action::CashProjection(scope) => Response::CashProjection { projection: crate::cashflow::project(&tx,id,&scope)? },
        Action::ForecastPreview {
            as_of,
            through,
            scenario_id,
        } => Response::ForecastPreview {
            snapshot: crate::forecast_history::preview(&tx, id, &as_of, &through, scenario_id)?,
        },
        Action::SaveForecast { reviewed, approve } => Response::ForecastSaved {
            snapshot_id: crate::forecast_history::save(&tx, id, *reviewed, approve)?,
        },
        Action::ForecastSnapshots => Response::ForecastSnapshots {
            earliest_as_of: crate::forecast_history::earliest_as_of(&tx, id)?,
            snapshots: crate::forecast_history::list(&tx, id)?,
        },
        Action::ForecastVsActual {
            snapshot_id,
            from,
            through,
        } => Response::ForecastVsActual {
            report: Box::new(crate::forecast_history::compare(
                &tx,
                id,
                snapshot_id,
                from.as_deref(),
                through.as_deref(),
            )?),
        },
        Action::AssetBook { through } => Response::AssetBook { book:crate::assets::book(&tx,&through)? },
        Action::PreviewAssetChange { change } => Response::AssetPreview { review:Box::new(crate::assets::preview(&tx,change)?) },
        Action::SaveAssetChange { reviewed,approve } => Response::AssetSaved { result:crate::assets::save(&tx,*reviewed,approve)? },
        Action::AccountValues { through } => Response::AccountValues {
            values: Box::new(crate::valuation::history(&tx, id, through)?),
        },
        Action::PreviewAccountValue(input) => Response::AccountValuePreview {
            review: Box::new(crate::valuation::preview(&tx, id, input)?),
        },
        Action::SaveAccountValue { reviewed, approve } => Response::AccountValueSaved {
            value_id: crate::valuation::save(&tx, id, *reviewed, approve)?,
        },
        Action::ReserveBook { as_of, due } => Response::ReserveBook {
            book: crate::reserves::book(&tx, id, &as_of, due.as_deref())?,
        },
        Action::PreviewReserve(input) => Response::ReservePreview {
            review: Box::new(crate::reserves::preview(&tx, id, input)?),
        },
        Action::SaveReserve { reviewed, approve } => Response::ReserveSaved {
            revision: crate::reserves::save(&tx, id, *reviewed, approve)?,
        },
        Action::SavingsGoal(scope) => Response::SavingsGoal {
            goal: Box::new(crate::savings_goal::read(&tx, id, scope)?),
        },
        Action::IncomeSpending(scope) => Response::IncomeSpending {
            mix: Box::new(crate::mix::read(&tx, (id != 0).then_some(id), scope)?),
        },
        Action::IncomeSchedules => Response::IncomeSchedules {
            schedules: crate::mix::sources(&tx, (id != 0).then_some(id))?,
        },
        Action::SpendingReport(scope) => Response::SpendingReport {
            report: crate::spending::read(
                &tx,
                (id != 0).then_some(id),
                scope,
                crate::spending::View::Spending,
            )?,
        },
        Action::HouseholdReport { month, through } => Response::Report {
            report: crate::report::command(
                &tx,
                &serde_json::json!({"command":"monthly_report","month":month,"through":through}),
            )?,
        },
        Action::ReconciliationPeriod { end } => Response::Period {
            period: crate::reconcile::period(&tx, id, end.as_deref())?,
        },
        Action::DraftReconciliation(close) => {
            operation_draft(&tx, id, ReviewedOperation::Reconcile(close))?
        }
        Action::WeeklyReview { as_of } => Response::WeeklyReview {
            review: crate::weekly_review::read(&tx, id, &as_of)?,
        },
        Action::AcknowledgeGap {gap,approve} => Response::Coverage {
            coverage:crate::export_windows::acknowledge(&tx,id,gap,approve)?,
        },
        Action::SaveStatementCoverage {input,span,revision,approve} => Response::Coverage {
            coverage:crate::export_windows::save_only(&tx,id,input,span,revision,approve)?,
        },
        Action::StatementInbox => Response::Inbox {
            inbox: crate::inbox::list(&tx, id)?,
        },
        Action::StatementBatch { batch_id } => Response::Batch {
            batch: crate::inbox::details(&tx, id, batch_id)?,
        },
        Action::ReviewStatementRows {
            batch_id,
            entry_ids,
            revision,
            approve,
        } => Response::ReviewResult {
            result: crate::inbox::acknowledge(&tx, id, batch_id, &entry_ids, revision, approve)?,
        },
        Action::StatementHistory => Response::Statements {
            statements: crate::reconcile::history(&tx, id)?,
        },
        Action::DraftCreditLimit { date, amount } => {
            operation_draft(&tx, id, ReviewedOperation::CreditLimit { date, amount })?
        }
        Action::DraftTransfer {
            destination_id,
            date,
            received_date,
            amount,
        } => operation_draft(
            &tx,
            id,
            ReviewedOperation::Transfer {
                destination_id,
                date,
                received_date,
                amount,
                destination_revision: revision(&tx, destination_id)?,
            },
        )?,
        Action::Payday {
            as_of,
            payday,
            buffer,
            scenario_id,
        } => Response::Payday {
            estimate: crate::payday::estimate(&tx, id, &as_of, &payday, &buffer, scenario_id)?,
        },
        Action::Outlook {
            changes,
            month,
            as_of,
            buffer,
            scenario_id,
        } => {
            let mut outlook = crate::budget::projection(
                &tx,
                id,
                &month,
                &as_of,
                scenario_id,
                cents(&buffer)?,
                false,
                &changes,
            )?;
            if let Some(rows) = outlook["rows"].as_array_mut() {
                for row in rows {
                    let row = row.as_object_mut().unwrap();
                    row.remove("planned");
                    row.remove("remaining");
                }
            }
            Response::Outlook { outlook }
        }
        Action::UpcomingBills { today } => Response::UpcomingBills {
            plan: crate::reminders::upcoming(&tx, id, &today)?,
        },
        Action::PreviewBillReminder(change) => Response::BillReminderPreview {
            reviewed: Box::new(crate::reminders::preview(&tx, id, change)?),
        },
        Action::SaveBillReminder { reviewed, approve } => Response::UpcomingBills {
            plan: crate::reminders::save(&tx, id, *reviewed, approve)?,
        },
        Action::BillsDue { from, through } => Response::Bills {
            events: crate::budget::bills_due(&tx, id, &from, &through)?,
        },
        Action::CompareScenarios(scope) => Response::ScenarioComparison {
            comparison: Box::new(crate::what_if::compare(&tx, id, scope)?),
        },
        Action::CreateScenario { name, approve } => Response::ScenarioSaved {
            scenario_id: crate::what_if::create(&tx, id, &name, approve)?,
        },
        Action::SaveScenarioMove { reviewed, approve } => Response::ScenarioSaved {
            scenario_id: crate::what_if::save(&tx, id, *reviewed, approve)?,
        },
        Action::ScenarioOptions => {
            let mut q =
                tx.prepare("SELECT id,name FROM scenarios WHERE account_id=?1 ORDER BY name")?;
            let rows = q
                .query_map([id], |r| {
                    Ok(serde_json::json!({"id":r.get::<_,i64>(0)?,"name":r.get::<_,String>(1)?}))
                })?
                .collect::<rusqlite::Result<Vec<_>>>()?;
            Response::Scenarios {
                variants: serde_json::json!(rows),
            }
        }

        Action::ExtractReceipt { text } => Response::Receipt {
            fields: crate::receipt::extract(crate::currency::code(&tx)?, &text)?,
        },
        Action::ReceiptMatches { date, total } => {
            let n = cents(&total)?;
            if n <= 0 {
                return Err("Enter a positive total.".into());
            }
            Response::Matches {
                rows: crate::receipt::matches(&tx, id, &date, -n)?,
            }
        }
        Action::DraftReceipt {
            reviewed,
            distinct_payment,
        } => {
            let posting = reviewed.posting(crate::currency::code(&tx)?)?;
            if !distinct_payment
                && !crate::receipt::matches(&tx, id, &posting.date, posting.cents)?.is_empty()
            {
                return Err(
                    "Review the existing amount matches before creating a separate payment.".into(),
                );
            }
            draft(&tx, id, vec![posting])?
        }
        Action::AttachEvidence {
            entry_id,
            text,
            approve,
        } => Response::Attached {
            evidence_id: crate::receipt::attach(&tx, id, entry_id, &text, approve)?,
        },
        Action::ReadEvidence { entry_id } => {
            tx.query_row(
                "SELECT id FROM entries WHERE account_id=?1 AND id=?2",
                params![id, entry_id],
                |_| Ok(()),
            )?;
            let mut q = tx.prepare(
                "SELECT text FROM receipt_evidence WHERE account_id=?1 AND entry_id=?2 ORDER BY id",
            )?;
            Response::Evidence {
                documents: q
                    .query_map(params![id, entry_id], |r| r.get(0))?
                    .collect::<rusqlite::Result<Vec<_>>>()?,
            }
        }

        Action::Query(scope) => query(&tx, id, scope)?,
        Action::PreviewTransaction(input) => Response::TransactionPreview {
            revision: revision(&tx, id)?,
            rows: reviewed_rows(&tx, id, &[input.entry(&tx, id)?])?,
        },
        Action::DraftTransaction(input) => draft(&tx, id, vec![input.entry(&tx, id)?])?,
        Action::AsbStatus => Response::AsbStatus { status: crate::bank::status(&tx, id)? },
        Action::PreviewBankImport { statement } => Response::BankPreview {
            review: Box::new(crate::bank::inspect(&tx, id, &statement)?),
        },
        Action::CommitBankImport { statement, review, decisions, approve } => Response::BankCommitted {
            result: crate::bank::commit(&tx, id, &statement, review, decisions, approve)?,
        },
        Action::TransactionRules => Response::ReviewResult{result:crate::rules::manager(&tx,id)?},
        Action::PreviewRule{rule} => Response::ReviewResult{result:crate::rules::preview(&tx,id,rule)?},
        Action::SaveRule{revision,rule,settings,approve} => Response::ReviewResult{result:crate::rules::save(&tx,id,&revision,rule,settings,approve)?},
        Action::ApplyRule{rule_id,stamp,entry_ids,approve} => Response::ReviewResult{result:crate::rules::apply(&tx,id,rule_id,&stamp,&entry_ids,approve)?},
        Action::ResolveFlags{entry_ids,revision,approve}=>Response::ReviewResult{result:crate::rules::resolve(&tx,id,&entry_ids,revision,approve)?},
        Action::UndoRule{history_ids,approve} => Response::ReviewResult{result:crate::rules::undo(&tx,id,&history_ids,approve)?},
        Action::SaveClearance{end,entry_ids,stamp,approve}=>Response::ReviewResult{result:crate::reconcile::mark(&tx,id,&end,&entry_ids,&stamp,approve)?},
        Action::Clearance{end,entry_ids,closing}=>Response::ReviewResult{result:crate::reconcile::totals(&tx,id,&end,&entry_ids,&closing)?},
        Action::PreviewImport(input) => Response::ImportPreview { review: import_review::inspect(&tx, id, input)? },
        Action::DraftImport {
            csv_mapping,
            fingerprint,
            format,
            text,
            date_order,
            source_name,
            expected_revision,
        } => {
            if matches!(format.as_str(), "ofx" | "qfx") && crate::bank::mapped(&tx, id)? {
                return Err("Use preview_bank_import for mapped OFX/QFX.".into());
            }
            if let Some(before) = expected_revision {
                if revision(&tx, id)? != before {
                    return Err("Register changed. Reopen the import preview.".into());
                }
            }
            let response = draft(
                &tx,
                id,
                super::mapped_statement(&tx, &format, &text, date_order.as_deref().unwrap_or("auto"), csv_mapping.as_ref())?,
            )?;
            if let Response::Draft { ref token,ref rows } = response {
                if let Some(expected)=fingerprint && expected!=crate::matching::digest(rows)? {
                    return Err("Match evidence changed. Reopen the statement.".into())
                }
                crate::rules::install(&tx)?;
                tx.execute("INSERT INTO statement_files(token,body) VALUES(?1,?2)",params![token,text])?;
                let source = crate::inbox::Source::new(&source_name, &format, &text)?;
                tx.execute(
                    "INSERT INTO statement_draft_sources VALUES(?1,?2)",
                    params![token, serde_json::to_string(&source)?],
                )?;
            }
            response
        }
        Action::Commit {
            token,
            rows,
            approve,
            confirm_duplicates,
            decisions,
            apply_suggestions,
            categories,
            remember_payees,
        } => commit(
            &tx,
            id,
            &token,
            rows,
            approve,
            confirm_duplicates,
            decisions,
            apply_suggestions,
            categories,
            remember_payees,
        )?,
    };
    tx.commit()?;
    Ok(result)
}
impl Action {
    // New actions must choose a file access mode explicitly at compile time.
    fn access_mode(&self) -> OpenFlags {
        match self {
            Self::Capabilities
            | Self::LedgerCheck {} | Self::VerifyRegisterUpdate(_) | Self::Categories {}
            | Self::AsbStatus
            | Self::TransactionRules | Self::PreviewRule{..} | Self::Clearance{..}
            | Self::PreviewBankScreen { .. } | Self::BankHolds { .. } | Self::SpendingOutlook(_)
            | Self::InspectCsv { .. } | Self::PreviewCsv { .. }
            | Self::PreviewImport(_)
            | Self::PreviewBankImport { .. }
            | Self::CalendarRange(_)
            | Self::BudgetBasis { .. }
            | Self::PreviewSalaryVersions(_) | Self::PreviewSalaryEdit(_)
            | Self::CompareBudgets(_) | Self::YearReview(_) | Self::PreviewYearBackfill(_)
            | Self::BudgetCheck(_)
            | Self::BudgetYear(_)
            | Self::BudgetHistory { .. }
            | Self::CategoryYear(_)
            | Self::PreviewBudgetSetup(_)
            | Self::PreviewBudgetRate(_)
            | Self::PreviewBudgetMove(_)
            | Self::BudgetPlans { .. }
            | Self::BudgetPlanView { .. }
            | Self::Accounts { .. }
            | Self::CashProjection(_)
            | Self::ForecastPreview { .. }
            | Self::ForecastSnapshots
            | Self::ForecastVsActual { .. }
            | Self::AccountInstitution
            | Self::PreviewInstitution { .. }
            | Self::AssetBook { .. } | Self::PreviewAssetChange { .. }
            | Self::AccountValues { .. }
            | Self::PreviewAccountValue(_)
            | Self::ReserveBook { .. }
            | Self::PreviewReserve(_)
            | Self::SavingsGoal(_)
            | Self::IncomeSpending(_)
            | Self::IncomeSchedules
            | Self::SpendingReport(_)
            | Self::HouseholdReport { .. }
            | Self::ReconciliationPeriod { .. }
            | Self::StatementInbox
            | Self::BillPostingReview(_)
            | Self::BillCheck { .. }
            | Self::WeeklyReview { .. }
            | Self::StatementBatch { .. }
            | Self::StatementHistory
            | Self::Payday { .. }
            | Self::Outlook { .. }
            | Self::UpcomingBills { .. }
            | Self::PreviewBillReminder(_)
            | Self::BillsDue { .. }
            | Self::ScenarioOptions
            | Self::CompareScenarios(_)
            | Self::Query(_)
            | Self::PreviewTransaction(_)
            | Self::ExtractReceipt { .. }
            | Self::ReceiptMatches { .. }
            | Self::ReadEvidence { .. } => OpenFlags::SQLITE_OPEN_READ_ONLY,
            Self::SaveRule{..} | Self::ApplyRule{..} | Self::UndoRule{..} | Self::ResolveFlags{..} | Self::SaveClearance{..}
            | Self::SaveBillReminder { .. }
            | Self::CreateScenario { .. }
            | Self::SaveScenarioMove { .. }
            | Self::SaveReserve { .. }
            | Self::SaveInstitution { .. }
            | Self::SaveAssetChange { .. }
            | Self::SaveAccountValue { .. }
            | Self::SaveForecast { .. }
            | Self::SaveSalaryVersions{..} | Self::SaveSalaryEdit{..}
            | Self::ClassifyTransfer(_) | Self::CorrectReviewGroup(_) | Self::ChangeYearPlan(_) | Self::SaveYearBackfill{..}
            | Self::AcknowledgeGap { .. }
            | Self::SaveStatementCoverage { .. }
            | Self::ConfirmBillPosting { .. }
            | Self::UpdateBillCheck(_)
            | Self::SaveCategoryYear { .. }
            | Self::SaveBudgetSetup { .. }
            | Self::SetBudgetBasis { .. }
            | Self::EditBudgetPlan { .. }
            | Self::DraftReconciliation(_)
            | Self::ReviewStatementRows { .. }
            | Self::DraftTransfer { .. }
            | Self::DraftCreditLimit { .. }
            | Self::DraftReceipt { .. }
            | Self::AttachEvidence { .. }
            | Self::DraftTransaction(_)
            | Self::SaveBankScreen { .. }
            | Self::CommitBankImport { .. }
            | Self::DraftImport { .. }
            | Self::Commit { .. } => OpenFlags::SQLITE_OPEN_READ_WRITE,
        }
    }
}

pub fn run(path: Option<String>) -> Result<serde_json::Value> {
    let mut input = String::new();
    io::stdin()
        .take(4 * 1024 * 1024 + 1)
        .read_to_string(&mut input)?;
    if input.len() > 4 * 1024 * 1024 {
        return Err("Request exceeds 4 MiB.".into());
    }
    request(&path.ok_or("Select an existing Moneywork file.")?,&input)
}

// Only deterministic, file-backed display reads can be reused. Never
// reuse approvals, integrity checks, evidence or time-based operations.
pub(crate) fn reusable(input:&str)->bool {
    let Ok(req)=serde_json::from_str::<Request>(input) else{return false};
    req.action.access_mode()==OpenFlags::SQLITE_OPEN_READ_ONLY &&
    matches!(req.action,Action::SpendingOutlook(_) | Action::BillCheck{..} | Action::BankHolds{..}
        |Action::BudgetBasis{..}|Action::BudgetPlanView{..}|Action::BudgetPlans{..}|Action::BudgetCheck(_)
        |Action::Accounts{..}|Action::CalendarRange(_)|Action::Payday{..}|Action::Outlook{..}
        |Action::CashProjection(_)|Action::Categories{}|Action::IncomeSchedules|Action::BillsDue{..})
}

pub(crate) fn request(path:&str,input:&str)->Result<serde_json::Value>{
    if input.len()>4*1024*1024{return Err("Request exceeds 4 MiB.".into());}
    let req: Request = serde_json::from_str(input)?;
    let flags = req.action.access_mode();
    let mut c = open_existing(path, flags)?;
    if matches!(req.action, Action::LedgerCheck {} | Action::VerifyRegisterUpdate(_)) {
        c.execute_batch("PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;")?;
    }
    Ok(serde_json::to_value(execute(&mut c, req)?)?)
}

pub(crate) fn open_existing(path: &str, flags: OpenFlags) -> Result<Connection> {
    let c = Connection::open_with_flags(path, flags)?;
    if c.query_row("PRAGMA application_id", [], |r| r.get::<_, i32>(0))? != 0x4D574B31 {
        return Err("Select an existing Moneywork file.".into());
    }
    crate::currency::validate(&c)?;
    c.execute_batch("PRAGMA foreign_keys=ON;PRAGMA busy_timeout=5000;")?;
    Ok(c)
}

#[cfg(test)]
mod tests;
