//! Pure calendar and liquidity calculations. One inclusive calendar day is the
//! smallest time unit. Cash is tested at each close, including after completion.
use super::*;
use crate::schedule::{Schedule, expand};
use std::collections::BTreeSet;

#[derive(Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub(super) struct Payment {
    label: String,
    offset: i32, // -1 follows the last day when the bar is resized
    share: String,
}
#[derive(Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Link {
    from: i64,
    relation: String,
    lag: i32,
}
#[derive(Clone, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub(super) struct Activity {
    #[serde(default)]
    cascade: bool,
    #[serde(default)]
    weekday: u32, // 0 for any date, ISO 1 to 7 for a particular day
    pub id: i64,
    pub name: String,
    pub category: String,
    pub kind: String,
    pub start: NaiveDate,
    /// A solved date does not replace the user's earliest-start constraint.
    #[serde(default)]
    scheduled: Option<NaiveDate>,
    duration: u32,
    amount: String,
    #[serde(default)]
    frequency: String,
    #[serde(default)]
    payments: Vec<Payment>,
    #[serde(default)]
    depends: Vec<Link>,
    #[serde(default)]
    fixed: bool,
    #[serde(default)]
    deadline: Option<NaiveDate>,
    #[serde(default)]
    excluded: bool,
}

#[derive(Serialize, Deserialize, Clone)]
pub(super) struct Point {
    pub day: NaiveDate,
    pub amount: i64,
    pub label: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    stage: Option<usize>,
}
#[derive(Serialize, Deserialize, Clone)]
pub(super) struct Span {
    pub id: i64,
    pub start: NaiveDate,
    pub finish: NaiveDate,
    pub total: i64,
    pub points: Vec<Point>,
    #[serde(default)]
    pub identity: String,
}

fn validate_name(name: &str) -> Result<()> {
    if name.trim().is_empty() || name.chars().count() > 120 || name.chars().any(char::is_control) {
        return Err("Use a name of 1 to 120 characters.".into());
    }
    Ok(())
}

pub(super) struct Limit {
    pub account: i64,
    pub floor: i64,
    pub closes: Vec<i64>,
    pub funding: bool,
}

impl Activity {
    fn last(&self) -> i64 {
        i64::from(self.duration) - 1
    }

    fn validate(&self, cut: NaiveDate, end: NaiveDate) -> Result<()> {
        validate_name(&self.name)?;
        let cost = cents(&self.amount)?;
        if self.weekday > 7
            || self.id <= 0
            || self.duration == 0
            || self.start <= cut
            || self.start > end
            || self
                .scheduled
                .is_some_and(|day| day < self.start || day > end)
            || self.last() > (end - self.start).num_days()
        {
            return Err(format!(
                "{} must fit between {} and {end}. Check start and duration.",
                self.name,
                cut.succ_opt().unwrap()
            )
            .into());
        }
        if !matches!(
            self.kind.as_str(),
            "Project" | "Expense" | "Income" | "Milestone"
        ) || (self.kind == "Milestone" && (cost != 0 || self.duration != 1))
            || (self.kind != "Milestone" && (cost <= 0 || self.category.trim().is_empty()))
        {
            return Err("Use a positive cost or income and a category. A milestone is one day with zero cost.".into());
        }
        if self.kind != "Project" && !self.payments.is_empty() {
            return Err("Payment stages belong to a project.".into());
        }
        if matches!(self.kind.as_str(), "Project" | "Milestone") && !self.frequency.is_empty() {
            return Err("Only expenses and income can repeat.".into());
        }
        if self.payments.len() > 256 {
            return Err("Use at most 256 payments per project.".into());
        }
        Ok(())
    }

    fn project(&self, cost: i64, start: NaiveDate) -> Result<Vec<Point>> {
        if self.payments.is_empty() {
            return Ok(vec![Point {
                day: start,
                amount: -cost,
                label: "On commencement".into(),
                stage: None,
            }]);
        }
        let percent = self.payments[0].share.trim().ends_with('%');
        let mut points = vec![];
        let (mut units, mut allocated) = (0, 0);
        for (stage, payment) in self.payments.iter().enumerate() {
            validate_name(&payment.label)?;
            let offset = match payment.offset {
                -1 => self.last(),
                n if n >= 0 && i64::from(n) <= self.last() => i64::from(n),
                _ => return Err("Place every payment inside the activity, or use Finish.".into()),
            };
            let share = payment.share.trim();
            if percent != share.ends_with('%') {
                return Err("Use percentages throughout or amounts throughout.".into());
            }
            let weight = cents(share.strip_suffix('%').unwrap_or(share))?;
            if weight <= 0 {
                return Err("Each share must be positive.".into());
            }
            plus(&mut units, weight)?;
            // Round cumulative cents, assigning every residual cent exactly once.
            let to_date = if percent {
                i64::try_from((i128::from(cost) * i128::from(units) + 5000) / 10000)?
            } else {
                units
            };
            points.push(Point {
                day: start + Duration::days(offset),
                amount: allocated - to_date,
                label: payment.label.trim().into(),
                stage: Some(stage),
            });
            allocated = to_date;
        }
        if units != if percent { 10000 } else { cost } {
            return Err("Payments must total exactly 100% or the project cost.".into());
        }
        points.sort_by_key(|p| p.day);
        Ok(points)
    }

    fn span(&self, start: NaiveDate) -> Result<Span> {
        let finish = start + Duration::days(self.last());
        let n = cents(&self.amount)?;
        let amount = if self.kind == "Income" { n } else { -n };
        let points = if self.excluded {
            vec![]
        } else if self.kind == "Project" {
            self.project(n, start)?
        } else if self.frequency.is_empty() {
            vec![Point {
                day: start,
                amount,
                label: self.name.clone(),
                stage: None,
            }]
        } else {
            let rule = Schedule {
                id: self.id,
                account_id: 0,
                name: self.name.clone(),
                start: start.to_string(),
                end: Some(finish.to_string()),
                cents: amount,
                frequency: self.frequency.clone(),
            };
            expand(&rule, start, finish)?
                .into_iter()
                .map(|e| {
                    Ok(Point {
                        day: date(&e.date)?,
                        amount: e.cents,
                        label: e.name,
                        stage: None,
                    })
                })
                .collect::<Result<Vec<_>>>()?
        };
        let mut total = 0;
        for p in &points {
            plus(&mut total, p.amount)?;
        }
        Ok(Span {
            identity: self.name.clone(),
            id: self.id,
            start,
            finish,
            total,
            points,
        })
    }
}

// Validate the graph before any candidate search. Keeping indices stable makes
// the editor order independent of the topological scheduling order.
pub(super) struct Network<'a> {
    items: &'a [Activity],
    index: BTreeMap<i64, usize>,
    order: Vec<usize>,
    end: NaiveDate,
}
impl<'a> Network<'a> {
    pub fn new(items: &'a [Activity], cut: NaiveDate, end: NaiveDate) -> Result<Self> {
        if items.len() > 500 {
            return Err("Use at most 500 activities per programme.".into());
        }
        let mut index = BTreeMap::new();
        for (i, a) in items.iter().enumerate() {
            a.validate(cut, end)?;
            if index.insert(a.id, i).is_some() {
                return Err("Duplicate activity identifier.".into());
            }
        }
        let mut counts = vec![0; items.len()];
        let mut children = vec![Vec::new(); items.len()];
        for (i, a) in items.iter().enumerate() {
            let mut seen = BTreeSet::new();
            for link in &a.depends {
                let &parent = index
                    .get(&link.from)
                    .ok_or("Remove links to missing activities first.")?;
                if !matches!(link.relation.as_str(), "FS" | "SS" | "FF" | "SF")
                    || !(-3660..=3660).contains(&link.lag)
                    || !seen.insert(link.from)
                {
                    return Err("Check the predecessor, relationship and lag.".into());
                }
                if items[parent].excluded && !a.excluded {
                    return Err("An included activity requires all its predecessors.".into());
                }
                counts[i] += 1;
                children[parent].push(i);
            }
        }
        let mut order: Vec<_> = (0..items.len()).filter(|&i| counts[i] == 0).collect();
        let mut step = 0;
        while step < order.len() {
            for &child in &children[order[step]] {
                counts[child] -= 1;
                if counts[child] == 0 {
                    order.push(child);
                }
            }
            step += 1;
        }
        if order.len() != items.len() {
            return Err("Circular dependency. Remove a link before scheduling.".into());
        }
        Ok(Self {
            items,
            index,
            order,
            end,
        })
    }

    fn dates(&self, trial: Option<(i64, NaiveDate)>) -> Result<Vec<NaiveDate>> {
        let mut dates = vec![self.end; self.items.len()];
        for &i in &self.order {
            let a = &self.items[i];
            let requested = a.scheduled.unwrap_or(a.start);
            let mut start = trial.filter(|t| t.0 == a.id).map_or(requested, |t| t.1);
            for link in &a.depends {
                let j = self.index[&link.from];
                let last = self.items[j].last();
                let offset = match link.relation.as_str() {
                    "FS" => last + 1,
                    "SS" => 0,
                    "FF" => last - a.last(),
                    _ => -a.last(),
                };
                start = start.max(dates[j] + Duration::days(offset + i64::from(link.lag)));
            }
            if a.fixed && start != requested {
                return Err(format!("{} is locked to {}.", a.name, requested).into());
            }
            if start + Duration::days(a.last()) > a.deadline.unwrap_or(self.end).min(self.end) {
                return Err(format!(
                    "{} would finish after its deadline or the forecast end.",
                    a.name
                )
                .into());
            }
            dates[i] = start;
        }
        Ok(dates)
    }

    pub fn layout(&self) -> Result<Vec<Span>> {
        let dates = self.dates(None)?;
        self.items
            .iter()
            .zip(dates)
            .map(|(a, d)| a.span(d))
            .collect()
    }

    pub fn solve(
        &self,
        id: i64,
        through: NaiveDate,
        cash: &[i64],
        reserve: i64,
        limits: &[Limit],
    ) -> Result<Value> {
        if cash.is_empty()
            || cash.len() as i64 != (self.end - through).num_days()
            || limits.iter().any(|l| l.closes.len() != cash.len())
        {
            return Err("Incomplete daily balances through the forecast end.".into());
        }
        let &i = self.index.get(&id).ok_or("Choose a project.")?;
        let a = &self.items[i];
        if a.kind != "Project" || a.fixed || a.excluded {
            return Err("Choose an included, unlocked project.".into());
        }
        let original = self.layout()?;
        let first = self.dates(Some((id, a.start)))?[i].max(through.succ_opt().unwrap());
        if original[i].start <= through {
            return Err("Commencement is in the actual period.".into());
        }
        let mut best: Option<(i64, Value)> = None;
        let mut previous = Value::Null;
        let mut tested = 0;
        let mut limit = None;
        let mut deltas = vec![0i64; cash.len()];
        for candidate in first.iter_days().take_while(|d| *d <= self.end) {
            if a.weekday != 0 && candidate.weekday().number_from_monday() != a.weekday {
                continue;
            }
            let dates = match self.dates(Some((id, candidate))) {
                Ok(d) => d,
                // Every dependency is monotone. A later date cannot restore
                // a missed deadline, a fixed successor or a truncated finish.
                Err(err) => {
                    limit = Some(err.to_string());
                    break;
                }
            };
            // Searching cannot move another activity's commitment or replay a
            // historical payment. Moving the network is a separate draft edit.
            if let Some(j) = (0..dates.len()).find(|&j| {
                j != i
                    && (!a.cascade || original[j].start <= through)
                    && dates[j] != original[j].start
                    && original[j].points.iter().any(|p| p.amount != 0)
            }) {
                limit = Some(format!(
                    "{} must keep its payment dates.",
                    self.items[j].name
                ));
                if dates[j] > original[j].start {
                    break;
                }
                continue;
            }
            deltas.fill(0);
            for (j, span) in original.iter().enumerate() {
                let shifted;
                let active = if dates[j] == span.start {
                    span
                } else {
                    shifted = self.items[j].span(dates[j])?;
                    &shifted
                };
                for point in &active.points {
                    if point.day > through {
                        let k = (point.day - through).num_days() as usize - 1;
                        plus(&mut deltas[k], point.amount)?;
                    }
                }
            }
            let (mut change, mut low, mut at) = (0, i64::MAX, 0);
            let (mut margin, mut limiting, mut limit_day) = (i64::MAX, None, 0);
            for (k, &close) in cash.iter().enumerate() {
                plus(&mut change, deltas[k])?;
                let value = close
                    .checked_add(change)
                    .ok_or("Candidate balance overflow")?;
                if value < low {
                    low = value;
                    at = k;
                }
                let room = value.checked_sub(reserve).ok_or("Reserve overflow")?;
                if room < margin {
                    margin = room;
                    limiting = None;
                    limit_day = k;
                }
                for l in limits {
                    let room = l.closes[k]
                        .checked_add(if l.funding { change } else { 0 })
                        .and_then(|n| n.checked_sub(l.floor))
                        .ok_or("Account floor overflow")?;
                    if room < margin {
                        margin = room;
                        limiting = Some(l.account);
                        limit_day = k;
                    }
                }
            }
            let when = through + Duration::days(at as i64 + 1);
            let constraint = through + Duration::days(limit_day as i64 + 1);
            tested += 1;
            let mut result = json!({"low":low,"when":when,"headroom":margin,"tested":tested,
                "limiting_account":limiting,"limit_day":constraint});
            if margin >= 0 {
                result["start"] = json!(candidate);
                result["finish"] = json!(candidate + Duration::days(a.last()));
                result["prior"] = previous;
                return Ok(result);
            }
            result["start"] = Value::Null;
            result["closest"] = json!(candidate);
            result["shortfall"] = json!(margin.checked_neg().ok_or("Shortfall overflow")?);
            if best.as_ref().is_none_or(|b| margin > b.0) {
                best = Some((margin, result.clone()));
            }
            previous = result;
        }
        let (_, mut result) = best.ok_or_else(|| {
            limit
                .clone()
                .unwrap_or_else(|| "No eligible complete start fits the forecast.".to_owned())
        })?;
        result["tested"] = json!(tested);
        result["limit"] = json!(limit);
        Ok(result)
    }
}
