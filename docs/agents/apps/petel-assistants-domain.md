# PetelAssistants — Domain Context

> Canonical: `docs/agents/apps/petel-assistants-domain.md`. Technical patterns: [petel-assistants.md](petel-assistants.md).

## Project purpose

The aim of the system is to allow localities to manage school assistants. The school assistants are managed per school year — expressed in Jewish years.

There are different types of school assistants (class/school/student level).

In order to employ an assistant (סייעת) there needs to be an entitlement (זכאות) for that year. The entitlement includes school, number of hours, start and end date (default based on the school year), type of assistant and student (if relevant).

It should be possible to manage people in the system that are assistants of other roles. People may have multiple roles.

Assistants will be allocated to an entitlement with a start and end date that must be in the range of the entitlement.

## Architecture

**Multi-tenancy:** Each local authority's data must be strictly isolated — users of authority A must never see authority B's data. Local authorities are modelled as `entities` in `shared_schema`. Schools and kindergartens are tenant-owned `institutions` in `assist_schema` (not shared entities).

**Shared (global) configuration:** Some reference data is shared across all tenants — entity types, assistant types, cities, the list of authorities themselves, and similar lookup tables. Security actions appear here. System attributes as well. This data is managed centrally and read by all.

Key system attributes:

| Name | id | Type | Purpose |
|---|---|---|---|
| `validate_israeli_id_checksum` | 20 | bool | System-wide toggle: when `true`, all Israeli national ID entries (entitlements, persons, and any future features) are validated against the Luhn-like checksum algorithm. Read via `IAttributeCache`. |
| `Security_PasswordPolicy` | — | string | Regex for password validation. |
| `Security_OtpEnabled` | — | bool | Whether email OTP is required at login. |
| `Security_SessionTimeoutMinutes` | — | integer | Idle session timeout in minutes. |

**Tenant-specific configuration:** Some configuration belongs to a specific local authority — users, user roles, permission sets, local settings, and others to be defined.

**Cross-entity persons:** A person (e.g. an assistant) may exist in more than one local authority. There is no shared identity record — each local authority holds a fully isolated copy of the person's data, with no linkage enforced at the database level between authorities. If the same physical person works for two authorities, they appear as two independent records, each fully owned by their respective authority. Any deduplication or identity matching, if needed in future, is an application-layer concern, not a schema constraint.

**SaaS deployment:** The application will be deployed as a SaaS product. The multi-tenancy model must scale horizontally with tenant count at zero operational overhead per new tenant. Schema-per-tenant is explicitly excluded. The required approach is two fixed PostgreSQL schemas regardless of tenant count — `shared_schema` for global reference data with no tenant ownership, and `assist_schema` for all operational data with mandatory `entity_id` on every table, filtered at the EF Core query level via global query filters. Adding a new local authority is an `INSERT` into `shared_schema.entities` only, with no schema or infrastructure changes.

**Encryption:** National IDs and emails must be encrypted in the database (use `DataEncryptionService` from `Petel.Core`). See [reference/conventions.md](../reference/conventions.md) for EF conversion patterns.

## Persons (people)

**Identity:** Each person belongs to exactly one tenant (`entity_id`). National ID (`id_number`) is unique per tenant — encrypted with deterministic AES for DB lookup and uniqueness. The same physical person in two authorities appears as two independent rows.

**Not all persons are assistants.** Role linkage (assistant for a Hebrew year, pupil, etc.) is added in later features. The person domain is shared infrastructure.

**Versioned main data:** `person_details` stores historical versions with `version`, `is_last_version`, `start_date`, and `end_date`. Default reads use the last version (`is_last_version = true`). Updates create a new version and close the previous row's `end_date`.

**Address history:** `person_addresses` keeps all addresses; exactly one row is `is_active = true` per person. Changes deactivate the current row and insert a new active row.

**Phone history:** `person_phones` supports multiple phone types (from `shared_schema.phone_types`). Exactly one active phone per `(person_id, phone_type_id)`.

**Field alignment:** Main person fields follow PetelATH `persons` columns (`first_name`, `last_name`, `gender`, `date_of_birth`, `email`, `position`, etc.).

**Year linkage:** The Assistants screen (`/year/{YearId}/assistants`) lists persons for the authority and shows year-scoped allocation status. List/search accept optional `yearId` to populate `HasAllocation` (any active entitlement allocation for that Hebrew year). Filters: name/ID search + allocated / not allocated. **View details** (`assistants_view_details`) opens a read-only modal with the person snapshot, allocation history across all Hebrew years (`GET persons/{id}/allocations` without `yearId`), and salary history matched to the person (`GET persons/{id}/salaries` via `matched_person_id`).

**Excel import:** Assistants page supports bulk create via `POST api/personsfileupload/preview` then `/upload`. Flow: select file → map columns → process. Mapped fields today: `id_number` (required) plus either `name` (split on first space into first/last; single token → last name `-`) or both `first_name` and `last_name`. Existing national IDs for the tenant are **skipped** (not updated). SQL action: `assistants_upload` (`add-persons-upload-action.sql`).

## Salary file upload

Manual Excel/CSV salary import for the logged-in authority. Entry points: context buttons on Main Dashboard and Year Management (`SalaryUploadModal`).

**Tables (assist_schema):** `salaries`, `salary_upload_processes`, `salary_upload_warnings`, `salary_field_mappings`, `salary_upload_file_logs`. SQL: `add-salary-upload.sql`, `add-salary-upload-file-logs.sql`.

**Period:** Stored as `period_year` + `period_month` (1–12). The batch upload reads both from one file column (`period`). The value is month and year in either order, split on `/`, `.`, `-`, or space. A 4-digit part, or a part greater than 12, is the year; a 2-digit year maps to 2000–2099. The month is `1`–`12` or a Hebrew or English month name. Two numbers that are both `1`–`12` (for example `03/04`) are rejected as ambiguous. A file may contain more than one period.

**Business key:** `(entity_id, period_year, period_month, national_id, department_id)`. The batch upload checks existing rows by period and department. One confirmation lists every period and department that already has rows. Confirm replaces only those departments (their salary rows, warnings, and current salary mismatches). Departments that are not already stored are inserted. Other departments in the same period stay. After the write, remaining rows for that period are moved onto the new `salary_upload_processes` row so month summaries and mismatches still cover the full period.

**Process registration:** Each period in a batch creates a `salary_upload_processes` row (`source = manual`). On completion: `row_count` and `total_salary_sum` are the full period after the upload, not only the new file. `salary_upload_file_logs` stores one row per file and period: file name, period, departments, record count from that file, date, and user. SQL: `add-salary-upload-file-logs.sql`.

**Column mapping:** The modal accepts up to 30 CSV/XLS/XLSX files, or a folder. Other files in a folder are skipped. One shared map applies to every file. Mappable fields: `national_id`, `department_id`, `department_name`, `position_percentage`, `total_salary`, `period`, plus `ignore` (התעלם). Entity-level saved map in `salary_field_mappings` (includes `id_includes_check_digit`). Headers already saved as a field or as `ignore:{header}` are not asked again. Any other header opens one mapping screen for the distinct headers. A file that lacks a required header is blocked with its name. Ignored columns may exist in only some files. Real fields cannot differ per file.

**National ID:** Encrypted deterministic AES at rest. When the map/upload flag says the ID includes a check digit, verify Israeli checksum; on failure save the row with `has_id_warning = true` and a `salary_upload_warnings` row (`invalid_id_checksum`). When it does not include a check digit, left-pad to 8 digits and append the computed check digit. After rows are saved, each `national_id` is matched to `persons` for the same entity using a canonical 9-digit form (left-pad) so a leading zero on salary rows still matches a person stored without it; when found, `matched_person_id` is set to `persons.id`.

**Allocation matching:** Stored in `salaries.matched_allocation_id`. After person matching (at upload and on recheck), each matched row is linked to an active `entitlement_allocations` row for the person whose date range overlaps the row's salary month (earliest-starting allocation when several overlap; a still-valid stored match is kept). When the stored allocation is no longer active/overlapping it is replaced or cleared. Active locality comparison splits further constrain the candidate set: a split department may match only allocations whose entitlement institution is that split’s school; other departments ignore allocations at any active split institution. A stored match that no longer satisfies those rules is dropped.

**API:** `GET api/salaryfileupload/period-exists`, `GET/PUT mapping`, `POST preview`, `POST upload`, `POST preview-batch`, `POST upload-batch`. The modal uses the batch endpoints. `upload-batch` returns 409 with the period-and-department list when `replaceConfirmed` is false and conflicts exist. Security actions: `maindashboard_salary_upload`, `yearmanagement_salary_upload`.

**View screen:** `/salaries` (`Salaries.razor`) — read-only table of uploaded salary rows. Entry points: context button on Main Dashboard; hub card on Year Management. Period buttons sit at the top of the page: abbreviated Hebrew month names (no amounts) for the school year (`StartDate`–`EndDate`, typically Sept–Aug). Default selected month is the previous calendar month when it falls in that year. From Year Management (`?fromYear=`) the year is fixed; from the main dashboard a Hebrew-year dropdown appears above the buttons. Summary cards under the buttons follow the active client filters: record count, total salary, משרות (sum of `position_percentage` / 100), distinct national IDs, unmatched-to-person count (click filters to unidentified; hover shows the full label), and matched rows without an allocation for the month (click filters to missing allocation). Filter row: person (name, national ID, or person id), department, ID warning, anomalies only, and clear. Rows linked to a current `data_mismatches` salary row (latest process for the period) show a red bell; click opens a read-only anomaly modal in four rows — person id, national ID, and name; department, position percent, and salary; allocation type, reason, and status; note. Mapped assistant type is not shown. Voided rows are omitted from the bell. API: `GET api/salaries?year=&month=` — each row includes `HasAllocationForPeriod`, derived from the stored `matched_allocation_id`. Anomalies for the bell: `GET api/salary-anomalies?year=&month=`. Security actions: `salaries_page_action`, `salaries_back`, `salaries_refresh`, `salaries_recheck`, `maindashboard_salaries_view`, `yearmanagement_salaries_view`. SQL: `add-salaries-view-actions.sql`, `add-salaries-recheck-action.sql`.

**Recheck (view screen):** the "בדיקת התאמות מחדש" context button (`salaries_recheck`) calls `POST api/salaries/recheck?year=&month=`, which re-runs person matching for the period's still-unmatched rows (picks up person records created after upload; sets `matched_person_id`) and then allocation matching for all matched rows (updates the stored `matched_allocation_id` — added, removed, or re-pointed). Returns counts (`NewlyMatchedPersons`, `AllocationsAdded`, `AllocationsRemoved`); the page then reloads and shows a summary modal listing the affected rows, diffed against the previously displayed data. Recheck also rebuilds the period's salary month summary and salary anomalies (status/notes on still-present rows are kept).

**Dev auto-allocation (test/demo data):** On `/salaries`, when `shared_schema.system_attributes` has `Show debug button` (`Id = 9999` or `Name = "Show debug button"`) set to `true`/`1`, an orange dev button (**יצירת שיבוצים אוטומטית (DEV)**) opens a dry-run preview modal (`POST api/salaries/dev-auto-allocate/preview?year=&month=`) and on confirm persists allocations (`POST api/salaries/dev-auto-allocate/apply?year=&month=`) + auto-rechecks the period. Processes unallocated paid rows (`matched_person_id != null && matched_allocation_id == null`) mapped via active `salary_department_mappings` against valid last-version unallocated entitlements overlapping the month, comparing in percentage for `position_type = percentage` types and in hours (`position_percentage / 100 * position_hours`, defaulting to `42.5` when `position_hours` is null) for hours-based types across three passes: (1) 1-to-1 exact match within tolerance (full entitlement hours), (2) 1-to-1 closest-fit where paid > entitlement (full entitlement hours), (3) best-fit multi-assistant packing on remaining entitlements where paid <= remaining (no capping/splitting). Both API endpoints enforce the same `Show debug button` gate (403 when disabled).

### Salary department mapping (tenant)

Payroll `department_id` values vary per authority. Tenant map `assist_schema.salary_department_mappings` (`department_id` → `assistant_type_id`, unique per entity). `assistant_type_id` is the default type used for salary matching. Extra types for the year-hub table live in `assist_schema.salary_department_mapping_types` (one row per extra type, unique per mapping). The hub money table groups a department that has extra types as department, then assistant type, then Meitar topic. Seeded extras: active `kindergarden_main` mappings also include `kindergarden_teacher` (גננת) and `kindergarden_help` (עוזרת גננת). Meitar topics `003` and `033` map to גננת, and `019` maps to עוזרת גננת, so the hub table can expand those types into topic lines. Inactive mappings are treated as unmapped. UI: `/salary-department-mappings` (סוג סייעת + סוגים נוספים), opened from Main Dashboard and Year Management (not from the salaries table). SQL: `add-monthly-ops.sql`, `add-salary-department-mapping-types.sql`.

### Locality comparison splits (tenant)

A locality can peel one salary department and one institute symbol out of the standard assistant-type hub totals. Table: `assist_schema.locality_comparison_splits` (`name`, `department_id`, `institution_symbol`, `is_active`). Unique among active rows: `(entity_id, department_id)` and `(entity_id, institution_symbol)`. The split department may keep its existing type mapping so debug month summaries stay type-based. An active split department counts as mapped for **לא ממופה**. UI: same `/salary-department-mappings` page (name, department, symbol, active). SQL: `add-locality-comparison-splits.sql`. API: `GET/POST/PUT api/locality-comparison-splits`, `GET api/locality-comparison-splits/hub-totals`.

Salary matching, anomalies, and dev auto-allocate load active splits and resolve the symbol to institution ids from the year roster, then master `institutions.symbol`. A split department matches only allocations at that school. Other departments skip allocations at any split school. A split department is mapped; `type_mismatch` is skipped when the allocation is at the split institution, because that school may hold more than one standard type.

Year-hub comparison (`BudgetVsSummaryPanel`) loads `hub-totals` with the same year query as Meitar totals. Each active split becomes its own table row: salary from that department, MUCARIM amount/FTE for that symbol, and entitlement budget FTE/hours at that institution. Those amounts are subtracted from the matching standard type rows (salary from the split department’s current type bucket; Meitar from MUCARIM rows of that symbol; budget FTE/hours from last-version valid entitlements at that institution, equal-split across Hebrew-year months). KPI totals stay the same. Split rows show when the type filter is **הכל**. Budget **calculate** stays by assistant type. Calculated types (`class_help` rate matrix, personal hours × participation) attribute budget amount per entitlement at the symbol, then equal-split. Types whose amount is not entitlement-calculated (`school_help`) still contribute FTE/hours to the split; their stored amount stays on the type row. MUTAVIM and CHESHBONIT have no institute code, so they stay on type rows.

### Monthly import summaries vs locked budget

After salary upload / recheck, after Meitar retrieve, and on demand from the budget screen (**חשב סיכומים מחדש**), `MonthlyImportComparisonService` persists per-**process** summary lines comparable to `yearly_budget_month_details` (grain: `assistant_type_id`).

**Budget version:** last **locked** yearly budget (`status = locked`, highest `version`) for the Hebrew year whose month range covers the import calendar month. If none locked, summaries are still stored with `has_budget = false` and null budget snapshot columns.

**Salary summaries** (`salary_month_summaries`): **include every imported payment row** — anomalies never exclude, reduce, or move money. Unmapped (or inactive) departments roll into a null `assistant_type_id` bucket that still holds those amounts. Type-mismatch rows stay under the **mapped department type**. `amount` = sum of `total_salary`; `fte` = sum of `position_percentage` / 100; `hours` = fte × effective weekly full-position hours for that municipality and the month’s Hebrew year (municipality override in `assist_schema.entity_full_position_hours` when set, otherwise shared `full_position_hours`, default 42.5). Hours are weekly; do not multiply by `weeks_per_month`. Process `row_count` / `total_salary_sum` must match the sum of summary `row_count` / `amount`. Debug UI: `/salaries/month-summary`. These latest-process lines also feed `yearly_budget_comparisons` (budget-screen vs-budget tab).

**Meitar summaries** (`meitar_month_summaries`): map `topic_code` → `meitar_topics.assistant_type_id` (shared, cross-system; topic codes are not shared across Meitar files). Unmapped topics → null-type bucket. Contributions: MUTAVIM `calculated_difference` + MUCARIM `calculated_difference` + CHESHBONIT `paid_amount` (null difference → 0). `hours` = sum of MUTAVIM `unit_count` only; `fte` = 0. Debug UI: `/meitar-data/month-summary`.

### Salary anomalies

Investigation report only — does not feed the salary vs-budget summary. Persisted rows live in `assist_schema.data_mismatches` (`source = salary`). The row snapshots the uploaded file (`national_id`, department, amounts, matched person and allocation, mapped vs allocation types) plus `check_code`, `message`, `notes`, and `status_id`. One primary reason per salary row (first match): `unmapped_department`, `unmatched_person`, `no_allocation_for_period`, `type_mismatch`, `invalid_id_checksum`. An active locality split department is treated as mapped. `type_mismatch` is skipped when the salary department is an active split and the matched allocation is at that split’s institution. A rerun keeps the open row when the same code still applies (status and notes stay, including `approved`). A different code or a cleared reason voids the open row (`is_current = false`, status `void`) and inserts a new `new` row when a reason remains. A new upload process starts at `new`. The old `salary_anomalies` table is left in place and is no longer read or written; `add-data-mismatches.sql` copies existing rows. `salary_upload_warnings` remains the upload-dialog checksum log. Debug UI: `/salaries/anomalies` loads `includeHistory=true` and defaults to current rows; the status filter can include void. The salary bell calls the same endpoint without `includeHistory`, so it only sees current rows. Statuses: `GET api/statuses?object=data_mismatch` (`new`, `approved`, `settled`, `note`, `void`). The client cannot set `void`.

## Hebrew years

**Global definition:** `shared_schema.hebrew_years` stores the Hebrew year label (`hebrew_year`), Gregorian `start_date` / `end_date`, and flags `is_current`, `is_previous`, `is_active`. System administrators set dates across the entire system via the Hebrew years admin screen.

**Validation:** Entitlement start/end dates must fall within the Hebrew year's date range. Defaults on create come from the year's dates.

## Gregorian / municipal fiscal year

Israeli municipal books follow the **Gregorian calendar year** (January–December). Education data (entitlements, allocations, yearly budget versions) remains keyed to the Hebrew school year (typically September–August). One fiscal year therefore spans **two** school-year budgets.

The calendar-year hub (`/gregorian/{Year}`) is a **composed read-only view**, not a second budget entity. For each month of year Y it uses the last non-deleted `yearly_budgets` row of the Hebrew year covering that month, then sums that version’s `yearly_budget_month_details` and `yearly_budget_comparisons` where `period_year = Y`. Salary and Meitar facts are already stored as calendar `period_year` + `period_month`. Operational create/edit/calculate/lock stays on the school-year screens.

## Yearly budget (תקציב שנתי)

Tenant-owned budget per Hebrew year with versions. Entry: Year Management nav card → `/year/{YearId}/yearly-budget` (**תקציב** year + month lines only). **סיכום מול תקציב** lives on the year hubs (`/year/{YearId}` and `/gregorian/{Year}`) via shared `BudgetVsSummaryPanel`: two dropdowns **חודש חישוב** and **חודש תחולה** (**חודש חישוב** lists the hub months plus **הכל**; **חודש תחולה** lists the effective months that exist in Meitar data for the selected calculation month, or every effective month in the data when **חודש חישוב** is **הכל**, plus **הכל**; Hebrew Sep–Aug vs Gregorian Jan–Dec; both default to the last available Meitar month in that year, else the last salary month, else the first month of the year; a stored user month from the last 24 hours overrides that default; if that default effective month is not available for the selected calculation month, **חודש תחולה** moves to the calculation month when that pair exists, else the last available effective month, else **הכל**), KPI cards, trend chart (default **הכנסה מול הוצאות**; **חודשי** default, then **מצטבר**; last user month and series mode stored per user for 24 hours), comparison table with one **כסף**/**משרות** switch for table and chart, and clickable **לא ממופה** modal (unmapped salary departments for the effective month, or the whole year when **חודש תחולה** is **הכל**; unmapped Meitar topics for the selected calc and effective months, with **הכל** dropping that side of the filter). Salary, budget, and expected income follow **חודש תחולה**. Meitar income is live-aggregated via `GET api/MeitarData/comparison-totals` (MUTAVIM `calculated_difference` + MUCARIM `calculated_difference` + CHESHBONIT `total_due`, mapped by `meitar_topics.assistant_type_id`; filter table `meitar_data_filter_values` remains retrieve-only per file). CHESHBONIT `paid_amount` is 0 when calc month equals effective month, so hub income uses the invoice `total_due`. When **חודש חישוב** is **הכל**, CHESHBONIT keeps the latest calc-month `total_due` per effective month and topic so restated invoices are not summed. A Meitar row is included when its calc month equals **חודש חישוב** (or every calc month when that dropdown is **הכל**) and its effective month equals **חודש תחולה** (or every hub effective month when that dropdown is **הכל**); rows with a null effective date are excluded. **הכל** on **חודש תחולה** sums salary and budget across the hub months. `comparison-totals` returns one row per calc month, effective month, assistant type, and Meitar topic (`TopicCode`, topic name, amount, received FTE, received weekly hours). `PeriodYear` / `PeriodMonth` are the effective month. The panel sums those topics back to the assistant type for KPI cards and the chart. Received FTE uses the effective month, but only MUTAVIM/MUCARIM rows with הפרש ≠ 0. Each topic’s `meitar_topics.unit_type` converts `unit_count`: `position` keeps the units as FTE; `weekly_hours` divides by that effective month’s Hebrew-year `full_position_hours` (default 42.5); `hours` divides by `full_position_hours × weeks_per_month` (default 4). Missing `unit_type` and CHESHBONIT contribute 0 FTE. For `kindergarden_help` topics other than `019`, received FTE is `unit_count ×` the kindergarten factor from MUCARIM `institution_code` and the Hebrew year covering the effective month (5 days → 1; 6 days → `1 + kindergarden_help_six_day_extra_pct / 100`). If the institution or days cannot be resolved, the `unit_type` conversion stays the FTE so the hub still loads. Missing `unit_type` still contributes 0 FTE. Topic `019` received FTE is the sum of last-version, not-cancelled, valid `kindergarden_help` entitlement `position_percentage` values whose dates overlap the effective month and whose `hebrew_year_id` is the Hebrew year covering that month (4 decimals), independent of the calculation-month filter. Topic `019` received weekly hours are the matching entitlement `hours` sum. Received weekly hours otherwise follow the inverse of the FTE conversion: `weekly_hours` keep `unit_count`; `hours` divide by `weeks_per_month`; `position` multiplies by `full_position_hours`; `kindergarden_help` topics other than `019` use received FTE × `full_position_hours`. If that effective month has those entitlements, `comparison-totals` adds a synthetic `019` total for FTE/hours even when no Meitar `019` row matches the selected calc month. Topics `003` and `033` keep the Meitar conversion. The money and positions tables share the same expandable tree: a salary department expands into its assistant types (the mapping default plus extras), and a type expands into topic lines when more than one topic has a non-zero amount or non-zero received FTE in the selected period. Topic lines on כסף show the Meitar amount only; topic lines on משרות show received FTE and received weekly hours only. Money KPI cards and the כסף table use שכר → הכנסה צפויה → הכנסה → הפרש מצפי (הכנסה − הכנסה צפויה) → מימון עירוני (שכר − הכנסה). The two difference columns use a darker background than the amount columns. Each assistant-type received FTE is the sum of its topic FTE values, and each department row sums its type children. Hub **לא ממופה** (`GET api/MeitarData/unmapped-topics?calcYear=&calcMonth=&effectiveYear=&effectiveMonth=`) also scans MUTAVIM + MUCARIM + CHESHBONIT. **הצג ערכי תקציב** (off by default) shows/hides all budget UI — budget KPI cards and variance, budget table columns, and chart pair controls that involve תקציב. SQL: `add-yearly-budget.sql`, `add-yearly-budget-actions.sql`, `add-yearly-budget-add-types-action.sql` (add-missing-types button), `add-class-assistant-budget-hours.sql` (calculate action + shared rates), `add-budget-hour-value.sql` (shared hour monetary value), `add-yearly-budget-comparisons.sql` (per-version comparison table), `add-yearly-budget-recalculate-summaries-action.sql` (rebuild salary/Meitar summaries), `add-assistant-type-position-hours.sql` (fill empty `assistant_types.position_hours` with 42.50).

**Tables (`assist_schema`):**

| Table | Role |
|---|---|
| `yearly_budgets` | Version header: `master_yearly_budget_id`, `version`, `is_last_version`, `status` (`open` / `locked` / `deleted`) |
| `yearly_budget_details` | Year-level lines per `assistant_type_id` for a specific version |
| `yearly_budget_month_details` | Monthly lines for that version (`period_year` + `period_month`) |
| `yearly_budget_comparisons` | Per-version month × assistant-type comparison: budget snapshot + latest salary actuals + Meitar income (MUTAVIM + MUCARIM + CHESHBONIT via `meitar_month_summaries`) |

**Lifecycle:** No auto-create on open — if there are no versions, the screen shows empty state with **גרסה חדשה** (creates version **0**). Open versions edit and save in place. Lock makes the version read-only. When the last non-deleted version is Locked, **גרסה חדשה** copies it to the next Open version. Soft-delete sets `status = deleted` and promotes the previous non-deleted version to `is_last_version` when needed.

**Months:** Gregorian months covering `hebrew_years.start_date`–`end_date` (inclusive by calendar month). On create/save, month values are an equal split of yearly FTE / hours / amount across those months; remarks are copied. Monthly rows are read-only in the UI for now.

**Calculate budget (חשב תקציב):** Enabled only on the open last version (`CanEdit`). `POST api/yearly-budgets/{id}/calculate`. Each assistant type has its own calculator. Implemented:

| Type | Amount hours (then `amount = hours × hour_value`) | Budget FTE / Hours written to the version |
|---|---|---|
| `class_help` | Shared rate-matrix hours (`class_assistant_budget_hours` by **class grade band** from `class_name`/`שכבה` — א–ו `elementary`, ז–ט `middle`, י–יב `upper` — + institution `is_special_education` + entitlement `class_classification_id`) × entitlement `ministry_participation_pct / 100`. Only `is_last_version && !is_cancelled && is_valid` | FTE = sum of entitlement `position_percentage`; Hours = sum of entitlement `hours` (same last/valid/not-cancelled filter; no participation factor). Rate-matrix failures still list, but those valid rows still count toward FTE/Hours |
| `medical_help`, `integration_help` | If the type is `level = personal`, amount hours stay sum of entitlement `hours × ministry_participation_pct / 100` | Same FTE / Hours sums as `class_help` |
| `kindergarden_help` | Amount stays deferred | FTE = sum of stored entitlement `position_percentage` (4 decimals); Hours = sum of entitlement `hours` |
| Other personal (`assistant_types.level = personal`) | Sum per type of entitlement `hours × ministry_participation_pct / 100` (`is_last_version && !is_cancelled && is_valid`) | Unchanged FTE; hours follow the amount-hours path |

Requires a row in `shared_schema.budget_hour_values` for the budget year; if missing, calculate fails with a Hebrew error (nothing saved). After amounts are written, re-split month rows for calculated types and for the position types (`class_help`, `medical_help`, `integration_help`, `kindergarden_help`). Unchanged types (e.g. `school_help`, `second_help`) keep existing FTE/hours/amount. Class-help missing school level / classification / rate → per-entitlement failure (does not block successful rows). Response includes summary (`TotalHours`, `TotalAmount`, counts) + class-help failure list.

**Version comparisons:** Creating or saving a budget version (new version, in-place save, calculate) rebuilds `yearly_budget_comparisons` for that version from all existing salary files and Meitar retrieves in the Hebrew year (latest process per month; Meitar amounts from MUTAVIM + MUCARIM + CHESHBONIT month summaries). The hub panel then replaces Meitar with live `comparison-totals` (same MUTAVIM + MUCARIM + CHESHBONIT sources, bucketed by calc month and effective month) and peels active locality comparison splits onto their own rows (`GET api/locality-comparison-splits/hub-totals`). Salary/Meitar import or recheck also rebuilds comparisons for every non-deleted version whose year covers that month. Opening a version with no comparison rows backfills them. Grain: `assistant_type_id` (null = unmapped). When **הצג ערכי תקציב** is on: budget KPI + variance cards, full table columns (budget amount/FTE + variances), and chart pair buttons including תקציב pairs plus משרות. When off: salary/Meitar KPIs only, salary/Meitar/FTE table columns only, chart locked to income vs expense in כסף (no תקציב pair buttons / משרות). Chart default pair is income vs expense. The FTE table shows **משרות תקציב** (when budget is on), **שעות תקציב**, **משרות שכר**, **שעות שכר**, **משרות שהתקבלו**, **שעות שהתקבלו**, **הפרש משרות** (received − salary), and **הפרש שעות** (received hours − salary hours). משרות values are shown to 2 decimal places on every Assistants screen. Hours on this table are **weekly hours**. Kindergarten-help FTE is stored at 4 decimals. When budget is on it also shows **הפרש שעות תקציב** (salary hours − budget hours) and **הפרש שכר** (salary − budget). Chart משרות mode can compare budget, salary, and received Meitar FTE. Persisted `meitar_month_summaries.fte` stays 0; the hub uses live `comparison-totals` FTE and weekly hours.

**Year-hub weekly hours:** **שעות תקציב** = stored monthly budget hours (yearly budget hours equal-split across months). Effective full-position hours for a municipality and Hebrew year are the municipality override when set, otherwise that year’s shared `full_position_hours` (default 42.5). **שעות שכר** = משרות שכר × those effective hours, including unmapped departments and locality-split rows. **שעות שהתקבלו** convert the same paid Meitar units as received FTE: `weekly_hours` units as-is; `hours` (topic 502) ÷ `weeks_per_month`; `position` (614/615) × effective full-position hours; `kindergarden_help` topics other than `019` = received FTE × effective full-position hours; topic `019` = overlapping `kindergarden_help` entitlement `hours`. Missing `unit_type` and CHESHBONIT contribute 0 hours. Never multiply weekly hours by weeks per month. The school-year hub can save or clear a municipality override; saving rebuilds that municipality’s salary month summaries for the year. The hub comparison table / type filter / chart hide assistant types whose visible metrics for the current period and unit are all zero (display-only; budget persistence still keeps all active types). Unmapped drill-down: `GET api/salary-department-mappings/unmapped` and `GET api/MeitarData/unmapped-topics` (optional `year`/`month`/`hebrewYearId`). Debug pages `/salaries/month-summary` and `/meitar-data/month-summary` still use process-level snapshots vs last locked budget.

**Recalculate summaries (חשב סיכומים מחדש):** Context button on any existing (non-deleted) version — not gated on `CanEdit`. `POST api/yearly-budgets/{id}/recalculate-summaries` force-rebuilds `salary_month_summaries` and `meitar_month_summaries` for every Gregorian month in the budget’s Hebrew year (latest process per month, current department / Meitar-topic mappings), then rebuilds `yearly_budget_comparisons` for every non-deleted version of that year. Use after mapping changes without re-uploading salary or re-retrieving Meitar. SQL: `add-yearly-budget-recalculate-summaries-action.sql`.

**API:** `GET api/yearly-budgets?yearId=` (last or empty shell with `CanCreateNewVersion`), `GET api/yearly-budgets/{id}`, `PUT api/yearly-budgets/{id}`, `POST …/calculate`, `POST …/recalculate-summaries`, `PUT …/lock`, `POST api/yearly-budgets/new-version?yearId=` (first v0 or next from locked), `PUT …/delete`. Comparison rows are returned on the budget DTO (`Comparisons`).

**Add missing assistant types (client-side prompt):** `CreateNewVersionFromLockedAsync` copies only the assistant types that existed on the source (locked) version — it does not re-sync against `shared_schema.assistant_types`, so a type created after the source version was locked stays absent from the new version until saved (`SaveAsync` always re-syncs against every active type, inserting missing ones with zero values). On the open budget screen, a **הוסף סוג סייעת** button appears in the context bar only when active assistant types (`GET api/assistant-types`) are missing from the currently displayed detail rows; it opens a picker to add the selected types as zero-value rows to the in-memory table, which then save normally via **שמור**. No dedicated API endpoint — purely a client-side reconciliation aid.

**Security:** `yearly_budget_page_action`, `yearly_budget_back`, `yearly_budget_refresh`, `yearly_budget_calculate`, `yearly_budget_recalculate_summaries`, `yearly_budget_save`, `yearly_budget_lock`, `yearly_budget_new_version`, `yearly_budget_delete`, `yearly_budget_add_types`, `yearmanagement_yearly_budget`.

## Year Elements hub (ניהול שנה — shared)

**Guideline:** Year-dependent shared pricing/rates (equal across all entities) belong under the side-menu **ניהול שנה** hub at `/year-elements` (`PageName`: `year_elements`), with **tabs per year element**. Do **not** put these rates in System Data or in per-entity tables. This is distinct from the **operational** year hub at `/year/{YearId}` (assistants, entitlements, tenant budget).

SQL: `PetelAssistants/SQL/add-class-assistant-budget-hours.sql`, `add-budget-hour-value.sql`, `add-full-position-hours.sql`, `add-hebrew-year-month-study-days.sql`, `add-meitar-topic-unit-type.sql`, `add-second-help-six-day-pct.sql`, `rename-six-day-pct-to-kindergarden-help.sql`. Menu: `year_elements` → `#year-elements`.

| Tab | Purpose |
|---|---|
| שעות תקציב סייעת כיתתית | `shared_schema.class_assistant_budget_hours` — one record per `(hebrew_year_id, school_level, is_special_education, class_classification_id)` with fields `hours` and `ministry_participation_pct`. School levels: `elementary` / `middle` / `upper`. MoE PDF columns: יסודי רגיל/מיוחד, חטיבה רגיל/מיוחד, חטיבה עליונה (special only). |
| ערך שעה | `shared_schema.budget_hour_values` — one monetary hour rate per `hebrew_year_id` |
| שעות משרה מלאה | `shared_schema.full_position_hours` — one shared full-position hours value per `hebrew_year_id` (default 42.5), `weeks_per_month` (default 4), and `kindergarden_help_six_day_extra_pct` (default 17.85). A municipality may override only the hours for that year in `assist_schema.entity_full_position_hours`. Hub and salary-summary hours use the override when present. Entitlement `position_percentage` still uses the shared year hours: `ROUND(hours / full_position_hours, 2)` except `kindergarden_help`, which stores the kindergarten study-day FTE at 4 decimals. Received Meitar FTE for `hours` topics uses hours and weeks. Saving this tab restores that year’s last-version `second_help` entitlements to type hours / FTE 1 and recalculates last-version `kindergarden_help` entitlements across entities. SQL: `add-entity-full-position-hours.sql`. |
| ימי לימוד בחודש | `shared_schema.hebrew_year_month_study_days` — `study_days` per `(hebrew_year_id, period_year, period_month)`. UI auto-lists Gregorian months of the school year (typically Sep Y–Aug Y+1 from `hebrew_years` dates); only days are editable; missing DB rows show empty (null), not zero. Input for later MoE-style monthly hour calcs (e.g. topic 502); not yet consumed by budget calculate. |

Future tabs (other assistant-type rate matrices, etc.) are added here as year elements.

**API:** `GET/PUT api/class-assistant-budget-hours`, `GET/PUT api/budget-hour-values?yearId=` (upsert one value for a year), `GET/PUT api/full-position-hours?yearId=` (shared year default), `GET api/full-position-hours/resolved?yearId=` (municipality-effective hours), `PUT/DELETE api/full-position-hours/override?yearId=` (municipality override), `GET/PUT api/hebrew-year-month-study-days?yearId=` (list/upsert months for a year).

**Security:** `year_elements_page_action`, `year_elements_back`, `year_elements_refresh`, `year_elements_class_hours_save`, `year_elements_hour_value_save`, `year_elements_full_position_hours_save`, `year_elements_study_days_save`.

SQL alter for participation field: `add-class-assistant-budget-hours-participation.sql`. Seeds: `seed-class-assistant-budget-hours-tashpu.sql`, `seed-class-assistant-budget-hours-tashpaz.sql` (same MoE matrix).

## Institutions (schools and kindergartens)

Each local authority owns institution **identity** rows in `assist_schema.institutions` (`entity_id` required; not shared across tenants). Stable `institutions.id` is the FK used by entitlements, Meitar SHARATIM, etc.

**Year roster (source of truth for a Hebrew year):** `assist_schema.institution_year_settings` — a row for `(entity_id, institution_id, hebrew_year_id)` means the institution is in that year’s list. Year-scoped attributes:

| Field | Values | Notes |
|---|---|---|
| `name` | string | Display name for that year (may change year to year) |
| `symbol` | VARCHAR(20) nullable | סמל מוסד; unique per entity × year when set |
| `institution_type` | `school`, `kindergarten` | Required |
| `school_level` | `elementary` / `middle` / `upper` | Required for schools; null for kindergartens. Legacy `high_school` migrates to `upper`. |
| `is_special_education` | bool | חינוך מיוחד — with `school_level` selects the MoE rate column |
| `is_external` | bool | מוסד מחוץ לרשות (personal entitlements for out-of-locality schools) |
| `locality_name` | VARCHAR(200) nullable | רשות / ישוב — required when `is_external` |

Master `institutions` keeps a last-known template of the same fields (synced on create/update). Year-aware APIs (entitlements, uploads, budget calculate, Meitar match) read the **year roster** row. SQL: `add-external-institution-and-source-name.sql`.

**UI:** `/year/{YearId}/org-units` (`api/org-units?yearId=`). Entry from the Year Management hub card **בתי ספר וגנים** (`yearmanagement_org_units`) or main dashboard **בתי ספר וגנים** (`maindashboard_org_units` → `/org-units?fromDashboard=1`). Side-menu `org_units` is inactive. The same screen includes inline calendar fields (see below). Summary cards count the current name/symbol search by school level (**סה"כ מוסדות חינוך**, **גן**, **יסודי**, **חטיבה**, **חטיבה עליונה**); kindergartens count as **גן** even when `school_level` is empty. Clicking a level card filters the roster to that level; clicking the active card again, or **סה"כ מוסדות חינוך**, clears the type and level filters. A record-count line shows how many rows match the current filter. Clicking an institute row opens a read-only modal of that institute’s active last-version entitlements for the year.

**Seed an empty year (mutually exclusive with an existing roster):**

1. **Copy from previous year** — `GET api/org-units/copy-status?yearId=`, `POST api/org-units/copy-from-previous?yearId=` (clones attributes + calendar fields; 400 if target already has rows). Action: `org_units_copy_from_previous`.
2. **First-time Excel/CSV upload** — `POST api/org-units/upload/preview`, `POST api/org-units/upload?yearId=` (preview → map → upload; match/create master by symbol; 400 if roster not empty). Action: `org_units_upload`.

After seed: manual add/edit; remove-from-year (`PUT api/org-units/{id}/remove-from-year?yearId=`) deletes the year row (blocked if active last-version entitlements exist). No re-upload/replace in v1.

SQL: `add-institutions.sql`, `add-institution-year-settings.sql`, `add-institution-year-roster.sql`, `merge-orgunits-calendar-settings.sql`.

### Institution year calendar settings

Same `institution_year_settings` table also stores school-calendar inputs for MoE topic **502** (medical companion) daily-hour averages — only for institutions **already in the year roster**:

| Column | Meaning |
|---|---|
| `school_days_per_week` | ימי לימוד בשבוע (e.g. 5 or 6) |
| `weekly_hours` | שעות שבועיות במוסד |
| `has_extended_school_day` | משתתף ביוח״א / יום לימודים ארוך |

UI: inline editable columns on `/year/{YearId}/org-units` (bulk save via `org_units_save_calendar`). Legacy route `/year/{YearId}/institution-year-settings` redirects to OrgUnits. API: calendar fields returned on `OrgUnitDto` from `GET api/org-units?yearId=`; bulk save `PUT api/institution-year-settings`.

**Later (not wired yet):** יוח״א weekly hours (beyond the flag) for the 502 addition; monthly hours = dailyAvg × study days from `hebrew_year_month_study_days`.

## System settings hub (הגדרות מערכת)

Central admin UI at `/system-data` (`SystemData.razor`, `PageName`: `system_data`) with tabs for shared reference data. Menu item: **הגדרות מערכת** (`#system-data`). SQL: `PetelAssistants/SQL/add-system-data-hub.sql`.

| Tab | Table | Notes |
|---|---|---|
| מאפייני מערכת | `system_attributes` | Add/edit + reload in-memory cache (`POST systemattributes/reload`) |
| סוגי סייעות | `assistant_types` | Includes `position_type` / `position_hours` |
| סוגי רשויות | `entity_types` | |
| שנות לימודים | `hebrew_years` | Create + edit dates/flags |
| אחוזי השתתפות משרד | `ministry_participation_options` | |
| ערכי סינון מיתר | `meitar_data_filter_values` | Used by Meitar retrieve |
| נושאי מיתר | `meitar_topics` | Lookup with optional `assistant_type_id` for monthly Meitar summary rollup; `match_by_percent` gates MUCARIM entitlement percent matching; `unit_type` (`position` / `weekly_hours` / `hours`) converts paid `unit_count` to received FTE |

Legacy routes `/assistant-types` and `/hebrew-years` redirect to the hub with the matching `?tab=`.

## Assistant types

Managed globally in `shared_schema.assistant_types` by the system manager (hub tab). Tenants read active types when creating entitlements.

Additional fields:

| Column | Values | UI label |
|---|---|---|
| `level` | code from `shared_schema.assistant_levels` | רמה (Hebrew `display_name`) |
| `position_type` | `weekly` / `monthly` / `daily` / `percentage` (nullable) | סוג משרה (שבועי / חודשי / יומי / אחוז משרה) |
| `position_hours` | `NUMERIC(8,2)` nullable | שעות משרה (weekly full-position hours, typically 42.50; used to derive entitlement hours when `position_type = percentage`, and to convert salary FTE to weekly hours). SQL `add-assistant-type-position-hours.sql` fills empty active types with 42.50 and does not overwrite a value already set. |
| `ministry_participation_pct` | `NUMERIC(5,2)` nullable | Default אחוז השתתפות משרד for bulk entitlement creates |

**Hours vs percentage:** When `position_type` is `weekly` / `monthly` / `daily`, entitlements are hours-based (`hours` + `hours_unit`). When `position_type = percentage`, the UI still takes 50/100 and derives `hours = position_hours × pct / 100` with `hours_unit = weekly`, except `kindergarden_help`, which sizes hours and FTE from kindergarten study days. SQL: `add-percentage-entitlements.sql`.

**Position ratio:** On every entitlement create or new version, store `position_percentage = ROUND(hours / full_position_hours, 2)` using that Hebrew year’s `shared_schema.full_position_hours` (1 = full position, 0.5 = half). Missing year row fails the write. UI shows אחוז משרה as `ratio × 100`. Salary `position_percentage` stays 0–100. Changing full-position hours does not rewrite existing entitlements, except `kindergarden_help`. SQL: `add-full-position-hours.sql`, `add-second-help-six-day-pct.sql`, `rename-six-day-pct-to-kindergarden-help.sql`.

**Kindergarten-help FTE:** For each `kindergarden_help` entitlement, read `institution_year_settings.school_days_per_week` for that kindergarten and Hebrew year. 5 days → FTE `1`. 6 days → FTE `1 + kindergarden_help_six_day_extra_pct / 100` (default `17.85` → `1.1785`). Any other or missing value fails create/recalc with a Hebrew error. Hours = `ROUND(FTE × full_position_hours, 2)`. Store the FTE on `entitlements.position_percentage` (`NUMERIC(8,4)`); do not recompute it as `ROUND(hours / full_position_hours, 2)`. Every entitled kindergarten gets that full study-day FTE. Recalc of existing last-version rows creates a new version. Saving the year percent or changing a kindergarten’s study days triggers that recalc. `second_help` entitlements use the type `position_hours` (typically `42.50` / FTE `1.00`).

**Assistant levels lookup:** `shared_schema.assistant_levels` (`code`, `display_name`, `sort_order`, `is_active`). Seeded: `personal`/אישי, `class`/כיתתי, `school`/בית ספרי, `kindergarten`/גן. `assistant_types.level` stores the English code (entitlement logic still uses `personal`). SQL: `add-assistant-levels.sql`. API: `GET api/assistant-levels`.

## Entitlements (זכאויות)

**Scope:** Tenant-owned rows in `assist_schema.entitlements`, filtered by `entity_id` and Hebrew year.

**Single combined screen** at `/year/{YearId}/entitlements`. Personal and institutional entitlements are managed in the same table with unified filters (kind, institution, assistant type, active status, allocation status: none / partial / full, validity: valid / invalid / all).

**Kind is derived from assistant type level** — there is no stored `entitlement_kind` column. The `level` field on `shared_schema.assistant_types` (values: `personal`, `class`, `school`, `kindergarten`) determines the entitlement type:
- `personal` → personal entitlement (pupil fields required)
- `class` / `school` / `kindergarten` → institutional entitlement (pupil fields null)

**Version history** (ATH student pattern on the same table). SQL: `add-entitlement-versioning.sql`.

| Column | Meaning |
|---|---|
| `master_entitlement_id` | Stable identity across versions (set to `id` on first insert) |
| `version` | Starts at 1; increments on each new version |
| `is_last_version` | Exactly one current row per master |
| `is_cancelled` | Cancel state on a version row |

List/read current rows with `is_last_version = true`. History: `GET api/entitlements/history/{masterEntitlementId}`.

**UI (entitlements screen):** Main table columns (client-side sortable except Actions): פעולות, סוג, סוג מוסד (גן / יסודי / תיכון from institution type + school level), מוסד, סוג סייעת, שעות / משרה, השתתפות משרד, הקצאה (icon: red dot none / yellow check partial / green check full), תאריכים, סטטוס. When the assistant type `position_type = percentage`, the hours column shows אחוז משרה as stored `position_percentage × 100`; otherwise hours + unit. Class name, pupil name, national ID, and class classification are not in the table — they appear on the details tab. Selecting a row opens a height-resizable bottom dock with three tabs: **פרטי זכאות** (default; same fields as the edit modal, plus ערוך), **הקצאות**, and **מיתר** (active MUCARIM match lines, MUTAVIM/GY shares + **התאם מיתר** recheck). History remains available via `GET api/entitlements/history/{masterEntitlementId}`.

**Cancel** creates a **new** version with `is_cancelled = true` / `is_active = false` (prior versions stay unchanged). Do not flip cancel in place. Route `PUT api/entitlements/{id}/deactivate` performs cancel-via-version.

**Editable after create** (any change creates a new version): `start_date`, `end_date`, `class_classification_id`, `ministry_participation_pct`, `pupil_first_name`, `pupil_last_name` (personal), cancel.

**Immutable after create (manual edit):** `hebrew_year_id`, `assistant_type_id`, `institution_id`, `hours`, `hours_unit`, `position_percentage`, `pupil_id_number`, `class_name`. Exception: `PUT api/entitlements/{id}/resolve-validity` may change pupil ID and institution on an **invalid** last version. Kindergarden-help recalc after a year-percent or study-day change creates a new version with the study-day FTE and hours.

**Hours unit (`hours_unit`):** `weekly` | `monthly` | `daily` (Hebrew: שבועי / חודשי / יומי). Same values on `entitlement_allocations.hours_unit` and on hours-based `assistant_types` / `meitar_topics` `position_type`. Percentage-based assistant types use `position_type = percentage`; stored entitlement `position_percentage` is the 0–1 ratio from hours / year full-position hours; derived hours use `hours_unit = weekly`. SQL CHECK: `add-daily-hours-unit.sql`. Hours are stored and compared in the declared unit as-is; budget calculate does **not** yet convert between units.

**MoE topic intent (calc deferred):**

| Topic | Model | Unit / participation | Drivers |
|---|---|---|---|
| **502** סייעת רפואית | Daily average × study days in month × hour cost × 75% | Prefer `hours_unit = daily`, 75% | `institution_year_settings` + `hebrew_year_month_study_days` (+ future יוח״א weekly hours) |
| **690** סייעת לילד חולה בבית | Hours × hour cost × 100% | Prefer `weekly` (or file quantity as-is), 100% | Entitlement `hours` only — no school days / יוח״א |

Map Meitar topic codes to assistant types in System Data (`meitar_topics.assistant_type_id`).

**Class classifications:** `shared_schema.class_classifications` (seeded from `petel_schema.special_needs_characterizations` when available). Optional FK `entitlements.class_classification_id`. API: `GET api/class-classifications`.

**Personal entitlements:**
- `pupil_id_number` (VARCHAR 9, exactly 9 digits, leading zero allowed) — Israeli national ID stored **encrypted** via deterministic AES.
- `pupil_first_name`, `pupil_last_name` — required.
- `institution_id` — the pupil's school/kindergarten (must belong to the authority).
- `class_name` — optional free text (immutable after create).
- Israeli ID checksum validation is gated by `system_attribute` key `validate_israeli_id_checksum` (bool, id=20 in production). This is a **system-wide flag** — it applies to all Israeli national ID entries across the application (entitlements, persons, and any future features). Read via `IAttributeCache.GetAttributeValue("validate_israeli_id_checksum")`.

**Institutional entitlements:**
- `institution_id` — the institution receiving the entitlement (required, must belong to the authority).
- `class_name` — required when assistant type `name = class_help`; optional otherwise. Immutable after create.
- Pupil fields (`pupil_id_number`, `pupil_first_name`, `pupil_last_name`) must be null.

**Ministry participation %** is selected from a dropdown backed by `shared_schema.ministry_participation_options` (seeded: 100%, 70%). Not free text.

**Overlap integrity** (against other masters where `is_last_version && !is_cancelled`, overlapping date ranges):
- Personal (`assistant_types.level = personal`): same `pupil_id_number`
- `class_help`: same `institution_id` + same `class_name`
- `school_help`: same `institution_id`
- `second_help` (סייעת שנייה): same `institution_id` (one active entitlement per kindergarten)
- `kindergarden_help` (עזר גן): same `institution_id`
- `kindergarden_teacher` (גננת): same `institution_id`

**Second-help pick-list (סייעת שנייה):** Context button on Entitlements (`entitlements_second_help`) opens `SecondHelpEntitlementsModal` — dual-pane drag/click list of active kindergartens (left = without entitlement, right = with). OK diffs vs initial load: unchanged → no-op; left→right → create `second_help` entitlement (year dates, type `position_hours`, weekly unit, ministry participation 100%); right→left → cancel-via-version. Cancels that still have an active allocation show a confirm warning before apply. APIs: `GET api/entitlements/second-help-status?yearId=`, `POST api/entitlements/second-help-apply`. SQL action: `add-second-help-entitlements-action.sql`. Budget calculate leaves `second_help` amount deferred and does not rewrite its FTE/hours.

**Kindergarden-help pick-list (עזר גן):** Context button (`entitlements_kindergarden_help`) opens `KindergardenHelpEntitlementsModal` — dual-pane drag/click list of active kindergartens (left = without entitlement, right = with). Apply creates or cancels; it does not set 50% or 100%. Create sizes hours and FTE from the kindergarten study days. Ministry participation from `assistant_types.ministry_participation_pct`. APIs: `GET api/entitlements/kindergarden-help-status?yearId=`, `POST api/entitlements/kindergarden-help-apply`. SQL: `add-kindergarden-help-entitlements-action.sql`. Budget calculate writes `kindergarden_help` FTE/hours from entitlements; amount stays deferred.

**Kindergarden-teacher sync (גננת):** Context button (`entitlements_kindergarden_teacher`) syncs one 100% entitlement per year kindergarten: add missing, cancel extras (institution no longer a year kindergarten). Entitlements page shows a discrepancy banner when active entitlement count ≠ kindergarten roster count. APIs: `GET api/entitlements/kindergarden-teacher-status?yearId=`, `POST api/entitlements/kindergarden-teacher-sync`. SQL: `add-kindergarden-teacher-entitlements-action.sql`.

**Business rules:**
- `institution_id` is required for **manual** create and for valid entitlements. Upload may persist `institution_id = null` when the file סמל is missing or unmatched (`missing_institution`).
- Pupil fields must be all-set or all-null (enforced by DB CHECK constraint).
- Dates must be within the Hebrew year bounds.
- The institution must belong to the logged-in authority when set (validated at service layer via tenant filter).
- Allocations (`entitlement_allocations.entitlement_id`) point at a **specific entitlement version**. Read paths that show allocations for the UI resolve sibling version ids via `master_entitlement_id`. Allocation create/update when entitlement dates change is a later iteration. **Do not allocate to `is_valid = false` rows.**

**Validity (import-with-flag):** SQL `add-entitlement-validity.sql` (+ `add-external-institution-and-source-name.sql`). Last-version rows may be `is_valid = false` with `invalid_reasons` (`invalid_pupil_id`, `invalid_support_code`, `missing_institution`). Source snapshot: `source_institution_symbol`, `source_institution_name`, `source_council_name`, `source_support_code`. Invalid rows appear on the entitlements screen (badge + filter) but are **excluded** from yearly budget calculate, new allocations, and salary allocation matching. Overlap checks still include them. Manual resolve (`entitlements_resolve_invalid` → `PUT …/resolve-validity`) creates a new version and **requires** `validity_resolved_reason` text. For `missing_institution` the UI offers: (A) link an existing year-roster institution, or (B) **register an external institution** (`is_external=true` + required `locality_name`, name/symbol prefilled from the file) then clear the flag. Re-upload re-evaluates flags (auto-heal if the institution was added or the ID/code is now valid) and does not require a reason.

### Institutional entitlements file upload

Ministry export (Excel/CSV) import for institutional entitlements (`class_help` / `school_help`). UI: Year Management button → `EntitlementUploadModal`. API always requires `yearId`. SQL: `add-entitlement-upload.sql`.

**Matching:** resolve institution by mapped `סמל מוסד` → `institutions.symbol` only (name is not validated). No auto-create. Unmatched or blank סמל → import as invalid (`missing_institution`, `institution_id` null, store `source_institution_symbol`). Natural key while unmatched: year + type + source symbol + class name. After the user links an institution, if another entitlement already exists for that institution+class, resolve is blocked (no silent merge).

**Support type:** `אוטומטית` → `class_help` (class name = `{שכבה}{מקבילה}`; `סוג כיתה` → `class_classifications` by id/foreign_id); `תגבור מוסדי` → `school_help`.

**Hours:** Excel annual hours ÷ 12 → weekly `hours` / `hours_unit = weekly`.

**Upsert:** natural key = year + assistant type + institution (+ class name for `class_help`), or source symbol while unmatched. Exact match → skip; diff (hours / participation / classification / institution / validity) → new historical version (upload may change hours); missing → create v1. Upload summary reports `invalid` separately from `errors`.

**Orphans:** after upload, return institutional entitlements for the year whose key was not in the file; UI lets the user tick and logically cancel (cancel-via-version).

### Class assistants file upload (סייעות כיתתיות)

Fixed-format Excel (no column mapping) for automatic class-help allocation by school. UI: Year Management and Entitlements → **העלאת סייעות כיתתיות** (`ClassAssistantEntitlementUploadModal`). API: `api/classassistantentitlementupload`. SQL: `add-class-assistants-entitlement-upload-action.sql` (`yearmanagement_class_assistants_upload`, `entitlements_class_assistants_upload`).

**Layout:** row 1 institute headers once (`סמל מוסד`, `שם מוסד`, `מעמד משפטי`, `ש"ש מאושרות`); then repeating blocks of institute detail → class header (`שכבה`) → class data rows (`שכבה`, `מס כיתות`, `סוג כיתה`, `ש"ש מאושרות`).

**Expansion:** each class data row creates `מס כיתות` entitlements of type `class_help`. `class_name = {שכבה}{n}` with continuous numeric index per institute+שכבה (e.g. `ג1`, `ג2`). Weekly hours = row `ש"ש מאושרות` ÷ `מס כיתות`. Dates = full Hebrew year.

**Matching:** institution by `סמל מוסד` → year roster symbol (needs `is_special_education` for the rate column). `סוג כיתה` → `class_classifications` by normalized Hebrew name (+ aliases to MoE characterization codes). Unmatched institution / classification / missing Year Elements rate → row error (not imported as invalid).

**Participation:** `ministry_participation_pct` from shared `class_assistant_budget_hours` for `(hebrew_year_id, school_level_from_שכבה, is_special_education, class_classification_id)`. School level from class grade: א–ו → elementary, ז–ט → middle, י–יב → upper (not from the institution’s `school_level`). Special/regular still from the institution. Same Year Elements matrix for all localities; snapshotted onto the entitlement. Upper + non-special has no MoE column (row error).

**Upsert / orphans:** natural key = year + `class_help` + institution + `class_name`. Exact match → skip; diff → new version; missing → create. Orphans scoped to `class_help` only for the year; UI cancel-via-version.

### Assistant approvals upload (PDF / Excel) — unified

Import Ministry approval PDFs (and Excel/CSV) for personal + school-help entitlements. UI: Entitlements → **העלאת אישורי סייעות** (`PersonalEntitlementUploadModal`). SQL: `add-personal-entitlement-upload.sql` (+ PDF convert action in `add-personal-approvals-pdf-action.sql`). Security action unchanged: `entitlements_personal_upload`.

**Input:** one PDF may **mix** page types — personal approval (`student_help`), school-help approval (`school_help` / תגבור מוסדי), and personal cancellation (ביטול). Excel/CSV path uses the same pipeline after column mapping. PDF path: `POST api/personalapprovalspdf/convert` → optional Excel download → preview/mapping → `POST api/personalentitlementupload/upload`.

**Shared field rules (approvals):** hours weekly as-is (not annual÷12). File participation is municipality % (`השתתפות הרשות`); store `ministry_participation_pct = 100 − fileValue`. Institution by `סמל מוסד` → year roster symbol only; unmatched → `missing_institution` / `is_valid = false`, store `source_institution_symbol` / `source_institution_name` / `source_council_name` (mapped from שם מוסד / שם רשות when present). Validity dates from file (`מתאריך` / `עד תאריך`). Optional Ministry letter date `תאריך אישור` → `entitlements.approval_date` (nullable; SQL `add-entitlement-approval-date.sql`).

| Row kind | Type | Pupil fields | Natural key | Version API |
|---|---|---|---|---|
| Personal approval | `student_help` | required | year + type + pupil ID | `ApplyPersonalUploadVersionAsync` |
| School-help approval | `school_help` | must be empty | year + type + institution (or source symbol) + **start date** (multi-period pages emit multiple rows) | `ApplySchoolHelpUploadVersionAsync` |
| Personal cancellation | — | ת.ז. required | cancel matching active `student_help` by pupil ID via `DeactivateEntitlementAsync` | summary `cancelled` |

**Personal ID / support code:** empty ID → row error. Failed checksum → `invalid_pupil_id`. Mapped `קוד תומכת חינוך` empty or ≠ `1` → `invalid_support_code` (skip check if column unmapped).

**Upsert:** exact match → skip; diff → new historical version; missing → create v1. Duplicate keys in the same file → row errors. Upload summary reports `invalid` and `cancelled` separately from `errors`.

**Orphans:** only for types that had at least one **non-cancellation** row in the file. Return last-version non-cancelled entitlements of those types whose key was not in the file; UI tick → cancel-via-version (`cancel-orphans` allows `student_help` and `school_help`). Cancellation-only files do not open orphan review.

**API:** `GET/PUT api/personalentitlementupload/mapping`, `POST preview`, `POST upload`, `POST cancel-orphans`. Mapping table: `personal_entitlement_field_mappings` (optional columns `approval_kind` / `approval_status`). Process audit reuses `entitlement_upload_processes`.

#### PDF → Excel extract (convert step)

Ministry PDF → Excel extract used by the upload wizard (and downloadable for review). **Convert alone writes no entitlements.** Output worksheet **אישורים**; file name prefix `assistant-approvals-`.

**Page classification** (per page; a file may mix kinds) is driven by `shared_schema.approval_type_wordings` (System Data → נוסחי אישורים), not hardcoded markers:

| Mapping columns | Behavior |
|---|---|
| `wording` + `match_mode` (`contains` / `exact`) | Unique wording; many wordings may share one `assistant_type_id` |
| `is_cancellation` | Cancellation path (`סטטוס` = ביטול) when matched |
| `required_fields` | JSON field keys validated on PDF convert and Excel import |
| `excel_label` / `sort_order` | Excel `סוג אישור` label; lower `sort_order` wins when several `contains` hits apply |

Seed covers the historical markers (`ביטול` / `בוטל` → cancellation + `student_help`; `תגבור מוסדית` / `תגבור מוסדי` / `תגבור מוסד` → `school_help`; default unmatched → `student_help`). Excel `סוג אישור` / `סטטוס` resolve through the same table via `ApprovalTypeWordingResolver`.

Hebrew in these PDFs often has empty ToUnicode CMaps; parser remaps Identity CIDs `U+02A0–U+02BA` → Hebrew (`+0x0330`), clusters letters by mid-Y, then reverses Hebrew tokens (not digit/date tokens) for logical RTL.

**Field extraction (label / line anchored):**

| Excel column | Source on page |
|---|---|
| סוג אישור / סטטוס | From page classification |
| תאריך אישור | Top-most `dd/MM/yyyy` → persisted as `entitlements.approval_date` on import |
| שם רשות / סמל רשות | Addressee line (`אל` / `מקומית`); reconstruct `מועצה מקומית {שם}` when `מועצה` glyphs are missing; 7–8 digit symbol just below |
| שם פרטי / שם משפחה | Personal pages: line starting with `שם` — see name split below (blank for school_help) |
| ת.ז. תלמיד | Personal pages: line with `ת ז` / `ת.ז` + 8–9 digit id (pad to 9) |
| קוד תומכת חינוך | Integer on the `תלמיד הלומד` / `קוד תומכת חינוך` line when present |
| מסגרת | `בגן` → `גן`; `בכיתה` → `כיתה`; else `חינוך מיוחד` when that phrase appears |
| שם מוסד / סמל מוסד | Prefer `במוסד` / `למוסד` / `מוסד` (not `מוסדית`); **סמל = 6 digits** from the body line when present (CC `למוסד` address tails trimmed) |
| שעות | `בהיקף של {n}` (school_help: one row per period block on the page) |
| מתאריך / עד תאריך | Approval: two dates on validity lines. Cancellation: `תחילת הביטול … מתאריך` → מתאריך only |
| השתתפות הרשות | Municipality % (`להשתתף במימון של {n}%`); blank on cancellation pages |

**Student name split** (after logical word order):

| Tokens | שם פרטי | שם משפחה |
|---|---|---|
| 2 | first | second |
| 3 and middle is `בן` | first | `בן` + third |
| 3+ otherwise | all but last | last |

**Validation / errors:** per-page warnings when required fields for that kind are missing; row is still exported. `errorCount` / `errors[]` surface warnings to the UI. Import row failures are listed at end of the upload step.

## Meitar data integration

Ministry budget data is queried from **PetelMeitar** via `MeitarDataService` (`IMeitarDataService`).

| Component | Location |
|---|---|
| Service | `PetelAssistants.Api/Services/MeitarDataService.cs` |
| API config | `MeitarApi:BaseUrl`, `MeitarApi:TimeoutSeconds` in appsettings |
| Symbol codes | `shared_schema.entities.symbol_code` on active `local_authority` rows |
| Filter config | `shared_schema.meitar_data_filter_values` (`file_name`, `filter_field`, `filter_value`) |

**Primary use case:** `QueryMutavimByTopicDescriptionsAsync()` loads symbol codes from local authorities and active filter rows from `meitar_data_filter_values` for `MUTAVIM` (typically `TopicCode`, per ApiReference), grouped by `filter_field` into one or more `{ field, valueList }` entries, then calls PetelMeitar `POST /api/data/query` with that `filters` array (Meitar's endpoint now accepts multiple field filters — and optionally a `periodList` — combined server-side with AND).

**Generic queries:** `QueryAsync()` accepts any supported file suffix (see `MeitarDataFileNames.All`). `QueryAllFileTypesAsync()` iterates all 19 documented file types.

SQL migration: `PetelAssistants/SQL/add-meitar-data-integration.sql`. API reference: `PetelAssistants/docs/ApiReference.md`.

### MUTAVIM + MUCARIM + SHARATIM + CHESHBONIT + GY retrieve (period pull into Assistants)

Manual retrieve from Main Dashboard / Year Management context buttons (`MeitarRetrieveModal` → `MeitarDataController`). One retrieve action pulls MUTAVIM (required) plus MUCARIM / SHARATIM / CHESHBONIT / GY003 / GY019 / GY033 (best-effort) for the period into the same `meitar_retrieve_processes` row. SQL: `PetelAssistants/SQL/add-meitar-mutavim-retrieve.sql`, `PetelAssistants/SQL/add-meitar-mucarim-retrieve.sql`, `PetelAssistants/SQL/add-meitar-sharatim-retrieve.sql`, `PetelAssistants/SQL/add-meitar-cheshbonit-retrieve.sql`, `PetelAssistants/SQL/add-meitar-gy-retrieve.sql`.

| Endpoint | Purpose |
|---|---|
| `GET api/meitardata/period-exists?year=&month=` | Whether MUTAVIM rows already exist for the current entity + period |
| `POST api/meitardata/retrieve` | Pull MUTAVIM (required) + MUCARIM / SHARATIM / CHESHBONIT / GY003 / GY019 / GY033 (best-effort) for the authority’s `symbol_code` and a single period; body: `{ periodYear, periodMonth, replaceExisting }` |
| `GET api/meitardata/period-exists-range?fromYear=&fromMonth=&toYear=&toMonth=` | Per-period existence + row counts for every period in the range (max 24 months) |
| `POST api/meitardata/retrieve-range` | Same as `retrieve`, looped once per period in `{ fromYear, fromMonth, toYear, toMonth, replaceExisting }` (max 24 months); continue-on-error across periods — one failed/skipped period does not abort the rest |
| `GET api/meitardata/mucarim?year=&month=&dateField=calc|effective` | Tenant-scoped list of stored `MeitarMucarimListItemDto` |
| `GET api/meitardata/cheshbonit?year=&month=&dateField=calc|effective` | Tenant-scoped list of stored `MeitarCheshbonitListItemDto` |
| `GET api/meitardata/gy003?year=&month=&dateField=calc|effective` | Tenant-scoped list of stored `MeitarGy003ListItemDto` |
| `GET api/meitardata/gy019?year=&month=&dateField=calc|effective` | Tenant-scoped list of stored `MeitarGy019ListItemDto` |
| `GET api/meitardata/gy033?year=&month=&dateField=calc|effective` | Tenant-scoped list of stored `MeitarGy033ListItemDto` |

**Period:** calendar `period_year` + `period_month` (1–12) — for the range endpoints, an inclusive sequence of such periods, capped at 24. `MeitarDataController.RetrieveOnePeriodAsync` holds the single-period logic (MUTAVIM + MUCARIM + SHARATIM + CHESHBONIT + GY003 / GY019 / GY033, one `meitar_retrieve_processes` row per period); both `retrieve` and `retrieve-range` call it — `retrieve` once, `retrieve-range` once per period in the range. If a period in a range already has data and `replaceExisting` is `false`, that period is skipped (not deleted, not duplicated) rather than failing the batch.

**Range UI bounds (`MeitarRetrieveModal`, format `YYYY/MM`):** from Main Dashboard (no year context) the allowed range is a fixed floor of **2024/09** through the previous calendar month; from Year Management (`/year/{YearId}`) the allowed range is clamped to that school year's own `StartDate`–`EndDate` (via `GET years/{id}`). Existing-data confirmation is a single uniform prompt (period count + total existing rows) — no per-period picker.

**Scope:** session entity only — never queries other authorities’ symbols. Requires `entities.symbol_code` on the logged-in authority.

**Single-call filtering (provider-side):** Meitar's `data/query` endpoint accepts multiple `{ field, valueList }` entries in `filters` plus a `periodList` (`MM/yyyy` months matched against `calcDate`) in one request; everything supplied is combined server-side with **AND**. Per-file helpers (`QueryMutavim…` / `QueryMucarim…` / `QuerySharatim…` / `QueryCheshbonit…`) build `filters` from **every** distinct `filter_field` group configured in `meitar_data_filter_values` for that file (e.g. `TopicCode`), plus `periodList = [MM/yyyy]` for the selected period, and send them together in a single call — the provider does all the filtering, so the returned rows need no local re-filtering. MUTAVIM's filter config is required; fails the whole retrieve if none configured. MUCARIM / SHARATIM / CHESHBONIT each have their **own** filter config (`file_name`) — missing config is best-effort (see sections below). `shared_schema.meitar_topics` is an admin lookup (hub tab) used for **monthly summary rollup** via optional `assistant_type_id`; it does **not** drive which topics are retrieved. Topic codes are not shared across Meitar files.

**Override:** re-retrieve for an existing period requires confirmation; on continue, prior `meitar_mutavim`, `meitar_mucarim`, `meitar_sharatim`, `meitar_cheshbonit`, `meitar_gy003`, `meitar_gy019`, and `meitar_gy033` rows for that period are deleted, then a new `meitar_retrieve_processes` row and fresh fact rows are inserted. After insert, `MonthlyImportComparisonService` builds `meitar_month_summaries` for the process from MUTAVIM + MUCARIM + CHESHBONIT. GY amounts are stored and shown on `/meitar-data` but are not included in month summaries or hub income.

**Tables (assist_schema):** `meitar_retrieve_processes`, `meitar_mutavim`. Rows store the full Meitar MUTAVIM payload except import metadata (`Id`, `SourceFile`, `ImportedAt`, `ImportRunId`): optional `effective_date`, `unit_count`, `cost`, `participation_percent`, `previous_calculated_amount`, `calculated_difference` were added by `add-meitar-data-view.sql` (rows retrieved before those columns existed have nulls until re-retrieved).

**Security actions:** `maindashboard_meitar_retrieve`, `yearmanagement_meitar_retrieve`.

#### MUCARIM (best-effort, alongside MUTAVIM)

MUCARIM ("recognised institutions") is pulled in the **same** `POST api/meitardata/retrieve` call via `IMeitarDataService.QueryMucarimForSymbolAndPeriodAsync()`, tied to the same `meitar_retrieve_processes.Id`.

**Best-effort semantics:** MUCARIM requires its own filter config row in `meitar_data_filter_values` (`file_name = 'MUCARIM'`). If that config is missing, or the MUCARIM query/mapping fails for any other reason, the MUTAVIM retrieve **still succeeds** — the failure is caught, logged, and recorded on the process (`mucarim_error`) instead of failing the whole request. The response includes a `mucarim: { rowCount, skipped, totalCalculated, error }` object and the `message` text reports both outcomes on separate lines.

**Table (assist_schema):** `meitar_mucarim` — `beneficiary_code`, `calc_date`, `effective_date`, `institution_code`, `institution_name`, `topic_code`, `topic_description`, `status`, `unit_count`, `percent`, `cost`, `calculated_amount`, `previous_calculated_amount`, `calculated_difference`, `unit_description`, plus the standard `process_id` FK / tenant / audit columns. `meitar_retrieve_processes` gained `mucarim_row_count`, `mucarim_total_calculated_sum`, `mucarim_error` (all nullable — null `mucarim_row_count` on old processes means MUCARIM wasn't attempted).

**Month summaries / hub live totals:** MUCARIM `calculated_difference` is included in `meitar_month_summaries` (and therefore `yearly_budget_comparisons.meitar_amount`) and in hub `GET api/MeitarData/comparison-totals` (one row per topic; the hub panel sums topics to `meitar_topics.assistant_type_id`) alongside MUTAVIM and CHESHBONIT. Persisted month-summary hours remain MUTAVIM `unit_count` only. Hub `comparison-totals` hours are received weekly hours from paid MUTAVIM and MUCARIM units.

**Entitlement matching (v1):** each MUCARIM line can link to **all** matching last-version valid entitlements. Keys: `topic_code` → `meitar_topics.assistant_type_id`; `institution_code` → year-roster `institution_year_settings.symbol` for the Hebrew year covering `effective_date` (fallback master `institutions.symbol`); effective **month** must overlap entitlement `start_date`–`end_date` and that Hebrew year must equal entitlement `hebrew_year_id`; **percent** (only when `meitar_topics.match_by_percent` is true for that topic) — MUCARIM `percent` must equal the entitlement’s effective % (tolerance 0.01). Effective entitlement % = stored `position_percentage × 100` when set, else `hours / assistant_types.position_hours × 100` when `position_hours` is set, else `ministry_participation_pct`. `class_help` still uses `ministry_participation_pct` (class-assistant topics use Meitar percent as ministry participation). If both sides lack a usable %, the percent gate is skipped; if only one side has a %, no match. Topics without `match_by_percent` match by type + institute + dates only. Seeded on for topic codes `171` and `361` (`PetelAssistants/SQL/add-meitar-topics-match-by-percent.sql`); editable in System Data → נושאי מיתר. No class-name key (MUCARIM has none) — every entitlement of the mapped type at the institution that passes the date (+ optional percent) gates is linked (1→N).

**Match tables (`assist_schema`):** `meitar_entitlement_match_processes` (run header: `source=mucarim`, `match_trigger` = `retrieve` | `period_recheck` | `entitlement`, optional period / entitlement, counts) and `meitar_mucarim_entitlement_matches` (`meitar_mucarim_id`, `entitlement_id`, `match_process_id`, `is_active`, `disabled_at` / `disable_user`). Unique active pair `(meitar_mucarim_id, entitlement_id)`. MUCARIM row delete (retrieve replace) cascades match rows.

**Recreate / disable:** every run disables active matches in scope (`is_active=false`) then inserts fresh active rows. Scopes: after retrieve for that period (best-effort — runs before month-summary rebuild so rebuild failures cannot skip rematch; does not fail MUTAVIM; match count/error reported in retrieve message); standalone period recheck; from one entitlement (disable that entitlement’s active MUCARIM matches, then search MUCARIM across periods by type/topics + institution symbol + date overlap + percent); automatically after creating a valid last-version entitlement with an institution (manual create, upload, bulk apply, or new version).

**Units check:** after each match run, and from **בדיקת אי-התאמות מחדש** (`POST api/meitar-mucarim-entitlement-matches/recheck-mismatches?year=&month=`, matches left as they are), each line that has active matches is compared to those entitlements. No matches means no units mismatch (an open one is voided). Tolerance `0.01`. A null `unit_count` mismatches. The rule follows the matched assistant type (`meitar_topics` → `assistant_types`): `class_help` and the type whose display name is סייעת רפואית compare `unit_count` to the sum of stored `entitlements.hours` (no unit conversion); `second_help` compares `unit_count` to the matched entitlement count (1 each); `kindergarden_help` compares `unit_count` to the sum of matched entitlement `position_percentage` (study-day FTE, 4 decimals). Other types are not checked. A failure writes `data_mismatches` (`source = mucarim`, `check_code = units_mismatch`) with `actual_value`, `expected_value`, and a Hebrew message. The same open code is updated and keeps its status. A line that now passes, or has no rule, voids the open row. The next failure inserts a new `new` row. `PUT api/data-mismatches/{id}/approve` toggles `approved` and `new`. `GET api/meitardata/mucarim` attaches the current mismatch (`MismatchId`, status, message, expected units).

**API:** `POST api/meitar-mucarim-entitlement-matches/recheck?year=&month=`, `POST …/recheck-mismatches?year=&month=`, `POST …/recheck-entitlement/{entitlementId}`, `GET …?year=&month=`, `GET …/by-entitlement/{entitlementId}`. `GET api/meitardata/mucarim` includes `ActiveMatchCount` per row. Match and mismatch-only results include `NewMismatchCount` and `VoidedMismatchCount`.

**Paid amount signal:** MUCARIM `calculated_difference` (הפרש) is what was actually paid toward the line; entitlement dock and MUCARIM summaries show it per linked line and as a filtered column total. Client filter **רק הפרש ≠ 0** (default on) on MUTAVIM/MUCARIM tabs and the entitlements Meitar dock hides null/zero-difference rows.

**UI:** `/meitar-data` MUCARIM tab — mismatch bell (danger when `new`, muted when `approved`) and **מספר יחידות** in danger color for an open unapproved mismatch, match-count column (opens linked entitlements; repeats the mismatch message), `calculated_difference` column with the filtered sum in the header, summary card for open unapproved unit mismatches, context buttons **בדיקת אי-התאמות מחדש** (`meitardata_mismatch_recheck`) and **בדיקת התאמות זכאות מחדש** (`meitardata_mucarim_entitlement_recheck`). The bell approves or clears approval (`meitardata_mismatch_approve`). From the linked-entitlements modal, a row click focuses that entitlement and **הצג במסך הזכאויות** filters the entitlements screen to the shown ids; entitlements back returns to Meitar with the modal open. Entitlements dock tab **מיתר** — list linked MUCARIM lines with הפרש and the filtered הפרש total in that column header + **התאם מיתר** (`entitlements_meitar_match_recheck`), and the recheck line includes new and voided mismatch counts.

SQL: `PetelAssistants/SQL/add-meitar-mucarim-retrieve.sql`, `PetelAssistants/SQL/add-meitar-mucarim-entitlement-matches.sql`, `PetelAssistants/SQL/add-data-mismatches.sql`.

#### MUTAVIM / GY entitlement matching with shares

MUTAVIM, GY003, GY019, and GY033 rows have no institution code, so each row links to **all** matching entitlements in the locality and stores each one's share. Service: `MeitarEntitlementShareMatchService`; calculation: `MeitarShareCalculator`. SQL: `PetelAssistants/SQL/add-meitar-entitlement-share-matches.sql`, which also maps topic `170` to `school_help`.

**Keys:** `topic_code` → active `meitar_topics.assistant_type_id`; last-version, valid, non-cancelled entitlements whose `hebrew_year_id` covers `effective_date` and whose dates overlap the effective month. Rows with a zero difference are matched too. For MUTAVIM with `match_by_percent`, `participation_percent` must equal `ministry_participation_pct` (tolerance 0.01). GY skips that check and does not narrow by subtopic, because institutions store no education stream.

**MUTAVIM share:** ratio = entitlement `hours` / max(row weekly hours, total matched hours). Row weekly hours come from `unit_count` and `unit_type`. Income = ratio × `calculated_amount`; hours = ratio × row hours; FTE = hours / effective full-position hours. Excess stays unallocated; a short row reduces every share in proportion. With no `unit_type` or no units, income is split by entitlement hours and hours/FTE are 0.

**GY share:** income = `calculated_amount` × entitlement FTE / total matched FTE. Each entitlement's hours and FTE are spread over the rows of the same GY file and effective month, weighted by absolute `calculated_amount`. The hours/FTE change is counted once for that group, on its first calculation.

**Stored values** (`assist_schema.meitar_entitlement_share_matches`, exactly one of `meitar_mutavim_id`, `meitar_gy003_id`, `meitar_gy019_id`, `meitar_gy033_id`): `share_hours`, `share_fte`, `share_amount` are the full share of the row. `allocated_hours`, `allocated_fte`, `allocated_amount` are the change since the previous calculation of the same line and effective month (beneficiary + topic; GY adds settlement, calculation code, and subtopic), so they can be summed across periods. No previous amount → full share. A previous amount whose earlier row is missing, or whose amount does not match, → income change = ratio × difference and hours/FTE change = 0. Rounding keeps the parts within the row total.

**Refresh:** after retrieve for each source with rows (best-effort), on period recheck, and after an entitlement is created, versioned, or cancelled. A period run also refreshes later calculations of the same effective months. An entitlement change recomputes every line of that type and year; uploads and bulk actions defer this to one run. Links are updated in place and stale links deleted. Run totals go to `meitar_entitlement_match_processes` (`source` = `mutavim` / `gy003` / `gy019` / `gy033`; `disabled_count` = removed links).

**API:** `api/meitar-entitlement-share-matches`: `POST recheck?source=&year=&month=`, `POST recheck-entitlement/{id}`, `GET by-line/{source}/{lineId}` (shares and unallocated remainder), `GET by-entitlement/{id}`. The MUTAVIM and GY list endpoints include `ActiveMatchCount`.

**UI:** `/meitar-data` MUTAVIM and GY tabs show a match-count column, a linked-entitlements modal, and **בדיקת התאמות זכאות מחדש**. The entitlements **מיתר** tab lists these shares, and **התאם מיתר** refreshes both kinds. Permissions are shared with MUCARIM matching. There is no units mismatch check, and shares do not feed the hub.

#### SHARATIM (special-needs class counts per school, best-effort)

SHARATIM is pulled in the **same** `POST api/meitardata/retrieve` call, right after MUCARIM, via `IMeitarDataService.QuerySharatimForSymbolAndPeriodAsync()`, tied to the same `meitar_retrieve_processes.Id`. It stores **one record per school per month**: the number of special-needs classes (`מספר כיתות`, Meitar field `ClassCount`) reported for that institution.

**Filter config:** `meitar_data_filter_values` row `(file_name = 'SHARATIM', filter_field = 'TopicCode', filter_value = '107')`, seeded by SQL and editable via the שרתים tab (reuses the generic `meitar_data_filter_values` admin UI — no code changes needed for a new `file_name`).

**Effective date = calc date:** Meitar's `data/query` filter API only supports `field IN (valueList)`, not cross-field equality, so this rule is enforced **locally** when mapping returned rows — a row is dropped (counted as skipped) unless `effectiveDate == calcDate`. This is on top of the provider-side `TopicCode = 107` filter.

**Best-effort semantics:** same as MUCARIM — a missing filter config or a failed query/mapping is caught, logged, and recorded on the process (`sharatim_error`) instead of failing the whole retrieve. The response includes a `sharatim: { rowCount, skipped, totalClassCount, error }` object and the `message` text reports a third line for SHARATIM.

**School and Hebrew-year linkage:** each row is best-effort matched to `assist_schema.institutions` by normalized `institution_code` → `institutions.symbol` (`institution_id`, nullable), and to `shared_schema.hebrew_years` by finding the year whose `start_date`–`end_date` range contains the row's `effective_date` (`hebrew_year_id`, nullable, plain column — no cross-schema FK, same convention as `entitlements.hebrew_year_id`).

**Table (assist_schema):** `meitar_sharatim` — `calc_date`, `effective_date` (both required — rows are only kept when equal), `institution_code`, `institution_name`, `topic_code`, `class_count` (`INTEGER`), `institution_id`, `hebrew_year_id`, plus the standard `process_id` FK / tenant / audit columns. `meitar_retrieve_processes` gained `sharatim_row_count`, `sharatim_total_class_count`, `sharatim_error` (all nullable, same convention as the `mucarim_*` columns).

**Not in month summaries:** like MUCARIM, SHARATIM rows have no month-summary rollup — only the list/view screen described below.

SQL migration: `PetelAssistants/SQL/add-meitar-sharatim-retrieve.sql`.

#### CHESHBONIT (invoice summary, best-effort)

CHESHBONIT is pulled in the **same** `POST api/meitardata/retrieve` call, after SHARATIM, via `IMeitarDataService.QueryCheshbonitForSymbolAndPeriodAsync()`, tied to the same `meitar_retrieve_processes.Id`.

**Filter config:** `meitar_data_filter_values` rows with `file_name = 'CHESHBONIT'` (typically `TopicCode` values) configured in System Data — not SQL-seeded.

**Best-effort semantics:** same as MUCARIM/SHARATIM — missing filter config or query/mapping failure is recorded on the process (`cheshbonit_error`) and does not fail MUTAVIM. Response includes `cheshbonit: { rowCount, skipped, totalPaid, error }` and a fourth message line.

**Table (assist_schema):** `meitar_cheshbonit` — `beneficiary_code`, `calc_date`, `effective_date`, `accounting_unit`, `topic_code`, `topic_description`, `total_due`, `paid_amount`, `payment_difference`, `debt_balance`, `monthly_execution_balance`, `notes`, plus standard `process_id` / tenant / audit columns. Process columns: `cheshbonit_row_count`, `cheshbonit_total_paid_sum`, `cheshbonit_error`.

**Month summaries / hub live totals:** CHESHBONIT `paid_amount` is included in `meitar_month_summaries` (and therefore `yearly_budget_comparisons.meitar_amount`). Hub `GET api/MeitarData/comparison-totals` uses CHESHBONIT `total_due` (one row per topic; the hub panel sums topics to `meitar_topics.assistant_type_id`) alongside MUTAVIM and MUCARIM, because `paid_amount` is 0 on the invoice month where calc equals effective. When the hub calculation month is **הכל**, comparison-totals still returns every calc-month invoice row; the panel keeps the latest calc-month `total_due` per effective month and topic. Persisted month-summary hours remain MUTAVIM `unit_count` only. Hub `comparison-totals` hours are received weekly hours from paid MUTAVIM and MUCARIM units. CHESHBONIT contributes 0 hours.

SQL migration: `PetelAssistants/SQL/add-meitar-cheshbonit-retrieve.sql`.

#### GY003 / GY019 / GY033 (kindergarten grant files, best-effort)

GY003, GY019, and GY033 are pulled in the **same** `POST api/meitardata/retrieve` call, after CHESHBONIT, via `QueryGy003ForSymbolAndPeriodAsync` / `QueryGy019…` / `QueryGy033…`, tied to the same `meitar_retrieve_processes.Id`.

**Query:** logged-in authority `symbol_code` + `periodList` only. These files are already topic-scoped (`003` / `019` / `033`), so retrieve does **not** require `meitar_data_filter_values` rows.

**Best-effort semantics:** same as MUCARIM/SHARATIM/CHESHBONIT — a query/mapping failure is recorded on the process (`gy003_error` / `gy019_error` / `gy033_error`) and does not fail MUTAVIM. Response includes `gy003` / `gy019` / `gy033`: `{ rowCount, skipped, totalCalculated, error }` and matching message lines.

**Columns:** Meitar query returns codes only (`beneficiaryCode`, `settlementCode`); `שם מוטב` and `שם ישוב` are not on the core payload. Shared stored fields: calc/effective date, settlement code, calc code, grant eligibility, topic code, subtopic description, cost, calculated amount / previous / difference. File-specific fields: GY003 children/percent/discount/parent/authority participation plus position/ofek columns; GY019 deviation children, mandatory children count, mandatory kindergarten positions; GY033 reported positions, kindergarten teachers count, priority teachers, plus the same position/ofek columns as GY003.

**Tables (assist_schema):** `meitar_gy003`, `meitar_gy019`, `meitar_gy033`. Process columns: `gy00x_row_count`, `gy00x_total_calculated_sum`, `gy00x_error`.

**Not in month summaries:** GY `calculated_difference` is stored and shown on `/meitar-data` only. It is not added to `meitar_month_summaries`, `comparison-totals`, or hub income.

SQL migration: `PetelAssistants/SQL/add-meitar-gy-retrieve.sql`.

### Meitar data view screen

**View screen:** `/meitar-data` (`MeitarData.razor`) — read-only tables of stored `meitar_mutavim`, `meitar_mucarim`, `meitar_sharatim`, `meitar_cheshbonit`, `meitar_gy003`, `meitar_gy019` and `meitar_gy033` rows, switched via a MUTAVIM/MUCARIM/SHARATIM/CHESHBONIT/GY003/GY019/GY033 tab toggle (all datasets are loaded together on each period change; switching tabs is client-side only). Entry points: context button on Main Dashboard (`/meitar-data`); hub card on Year Management (`/meitar-data?fromYear={yearId}`). Period filter is calendar year + month (server reload) applied to a date column, not to `period_year`/`period_month`, and is shared by all tabs:

- **From Year Management:** defaults to September of the Gregorian year in which the Hebrew year starts (via `GET years/{id}` → `StartDate`); filters by **calc date** only (date-field selector hidden). Back returns to `/year/{yearId}`.
- **From Main Dashboard:** a selector chooses the filter column — **calc date (תאריך חישוב)** or **effective date (תאריך תחולה)** (rows with null `effective_date` are excluded when filtering by effective date). Defaults to the previous calendar month. Back returns to `/maindashboard`.

Month buttons use the year hub's compact style (`analysis-month-buttons`) and abbreviated labels.

**Column filters:** every column header on all seven tabs has a filter button that opens an Excel-style menu (`MeitarColumnFilterMenu`, state in `MeitarColumnFilters`): search, **בחר הכל**, one checkbox per distinct displayed value (**ריק** for blanks), **אישור**, **ביטול**, **נקה סינון**. The menu lists values left by the other active filters. Column filters combine with each other and with the shared text box and **רק הפרש ≠ 0**, so summary cards, counts, and header totals follow them. Each tab keeps its own column filters; they reset when the month, year, or date field changes and survive refresh and rechecks. The return URL from the entitlements screen carries the active tab's column filters (`colFilters`).

**MUTAVIM tab:** beneficiary code, calc date, effective date, topic code/description, unit count, cost, participation percent, calculated amount, previous calculated amount, calculated difference — import metadata is not shown. Client-side filter: topic code/description, plus **רק הפרש ≠ 0**. Summary cards (record count, total calculated sum, distinct topics) follow the filter. Filtered sums sit in the headers above **עלות**, **סכום מחושב**, **סכום קודם**, and **הפרש**.

**MUCARIM tab:** unit-mismatch bell, entitlement match count (click → linked entitlements modal), calc date, effective date, institution code/name, topic code/description, status, unit count (danger color when the open mismatch is unapproved), percent, cost, calculated amount, previous calculated amount, calculated difference (הפרש = paid), unit description. Client-side filter (shared text box): topic code/description or institution code/name, plus **רק הפרש ≠ 0**. Summary cards (record count, total calculated sum, total calculated difference, distinct institutions, rows with entitlement matches, open unapproved unit mismatches) follow the filter. Filtered sums sit in the headers above **מספר יחידות**, **עלות**, **סכום מחושב**, **סכום קודם**, and **הפרש**. Period match recheck and units-check rerun buttons when this tab is active.

The linked-entitlements modal lists the matched last-version entitlements. Clicking a row opens `/year/{HebrewYearId}/entitlements?focusId={entitlementId}` and focuses that row. Footer **הצג במסך הזכאויות** opens the same entitlements screen filtered to the modal’s entitlement ids (`?ids=`). Both navigations pass `returnTo` so entitlements **חזרה לנתוני מיתר** restores the Meitar month, MUCARIM tab, client filters, and the same modal (`openMucarimId`). Match list rows include `HebrewYearId` from the entitlement.

**SHARATIM tab:** calc date, effective date, institution code/name, topic code, class count — no calculated-amount columns (this dataset is class counts, not budget). Client-side filter (shared text box): topic code or institution code/name. Summary cards (record count, distinct institutions, total class count) follow the filter; the class-count sum also sits in the header above **מספר כיתות**.

**CHESHBONIT tab:** beneficiary code, calc/effective date, accounting unit, topic code/description, total due, paid amount, payment difference, debt balance, monthly execution balance, notes. Client-side filter: topic / accounting unit / beneficiary. Summary cards (record count, total paid, total due, distinct topics) follow the filter. Filtered sums sit in the headers above **סה״כ לתשלום**, **שולם**, **הפרש תשלום**, **יתרת חוב**, and **יתרת ביצוע חודשי**.

**GY003 / GY019 / GY033 tabs:** stored GY columns with the CSV Hebrew headers (codes only; no beneficiary/settlement names). Client-side filter (shared text box): topic code, subtopic description, settlement code, or calc code. Summary cards (record count, total calculated, total calculated difference) follow the filter. Filtered sums sit in the headers above amount columns. Columns are defined in code (`MeitarColumn`), and a column is hidden when every row loaded for the selected month is null or blank. Zero counts as a value. **זכאויות**, **חודש חישוב**, and **חודש תחולה** are always the first three columns, in that order, and always stay visible. **סמל מוטב** is not shown.

**API:** `GET api/meitardata?year=&month=&dateField=calc|effective` — tenant-scoped list of `MeitarMutavimListItemDto`. `GET api/meitardata/mucarim?year=&month=&dateField=calc|effective` — tenant-scoped list of `MeitarMucarimListItemDto` (includes `ActiveMatchCount`). `GET api/meitardata/sharatim?year=&month=&dateField=calc|effective` — tenant-scoped list of `MeitarSharatimListItemDto`. `GET api/meitardata/cheshbonit?year=&month=&dateField=calc|effective` — tenant-scoped list of `MeitarCheshbonitListItemDto`. `GET api/meitardata/gy003|gy019|gy033?year=&month=&dateField=calc|effective` — tenant-scoped lists of the matching GY DTOs. Month summary vs locked budget: `GET api/meitar-month-summaries?year=&month=` (`/meitar-data/month-summary`, MUTAVIM + MUCARIM + CHESHBONIT amounts). MUCARIM entitlement matches: `api/meitar-mucarim-entitlement-matches` (see MUCARIM section).

**Security actions:** `meitardata_page_action`, `meitardata_back`, `meitardata_refresh`, `meitardata_mucarim_entitlement_recheck`, `meitardata_mismatch_recheck`, `meitardata_mismatch_approve`, `maindashboard_meitar_view`, `yearmanagement_meitar_view`. SQL: `add-meitar-data-view.sql` (also adds the `effective_date` column), `add-meitar-mucarim-entitlement-matches.sql`, `add-meitar-cheshbonit-retrieve.sql`, `add-meitar-gy-retrieve.sql`, `add-data-mismatches.sql`. The MUCARIM, SHARATIM, CHESHBONIT and GY tabs reuse the same page actions; entitlement-side match button uses `entitlements_meitar_match_recheck`.

## Related

- Year management UI flow: [PetelAssistants/docs/year-management-screens.md](../../PetelAssistants/docs/year-management-screens.md)
- Tenancy implementation: [petel-assistants.md](petel-assistants.md)
