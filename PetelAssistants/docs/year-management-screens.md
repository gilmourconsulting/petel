# Year Management Screens

## Purpose

After login, the user lands on the main dashboard and selects either a **Gregorian calendar year** (treasurer / municipal books, Jan–Dec) or a **Hebrew school year** (operational work). School-year-scoped tenant work (assistants, entitlements, yearly budget) flows through `/year/{YearId}`. Calendar-year views at `/gregorian/{Year}` compose overlapping school-year budgets and actuals; they are read-only.

Separately, system admins configure **shared year-dependent rates** (equal across entities) via the side-menu hub **ניהול שנה** (`/year-elements`). See domain doc § Year Elements hub.

Domain context: assistants and entitlements are managed per Jewish school year. Municipal fiscal year is Gregorian. See [petel-assistants-domain.md](../../docs/agents/apps/petel-assistants-domain.md) for business rules.

## Navigation flow

```
/maindashboard
    ├── left: gregorian year → /gregorian/{Year}   (treasurer hub, Jan–Dec)
    │       ├── /gregorian/{Year}/assistants
    │       ├── /gregorian/{Year}/entitlements
    │       ├── /gregorian/{Year}/budget
    │       ├── /salaries?fromGregorianYear=
    │       └── /meitar-data?fromGregorianYear=
    └── right: school year → /year/{YearId}        (operational hub)
            ├── /year/{YearId}/assistants       (סייעות)
            ├── /year/{YearId}/entitlements     (זכאויות)
            ├── /year/{YearId}/yearly-budget    (תקציב שנתי)
            ├── /year/{YearId}/org-units        (בתי ספר וגנים — roster + calendar)
            ├── /salaries                       (שכר)
            └── /meitar-data                    (מיתר)

Side menu
    └── ניהול שנה → /year-elements     (Year Elements — shared year rates hub)
            ├── tab: class-assistant-hours
            ├── tab: hour-value
            └── tab: full-position-hours
```

- **Main dashboard** (`MainDashboard.razor`, `/maindashboard`): context buttons stay on the left — **העלאת קובץ שכר**, **נתוני שכר**, **שליפת נתוני מיתר**, **נתוני מיתר**, **מיפוי מחלקות שכר**, **בתי ספר וגנים** (`maindashboard_org_units` → `/org-units?fromDashboard=1`, redirects to the current Hebrew year), **שאלות AI** (`maindashboard_ai_chat` → `/ai-chat`). Center of the page is a two-column year picker (visual left = **שנה לועזית** current/previous + בחר שנה; visual right = **שנת לימודים** current/previous + בחר שנה). Gregorian click → `/gregorian/{Year}`. School-year click → `/year/{YearId}`.
- **Gregorian year hub** (`GregorianYearManagement.razor`, `/gregorian/{Year}`): treasurer view for calendar year Jan–Dec. A short KPI line (net municipal, salary-vs-budget variance, Meitar income) plus five **clickable** cards mirroring the school-year hub (single-row, compact height). Below the cards: **ניתוח נתונים** panel (`BudgetVsSummaryPanel`) with **חודש חישוב** and **חודש תחולה** dropdowns (Jan–Dec), KPI cards, a trend chart that starts collapsed (**הצג גרף**, default series **הכנסה מול הוצאות** when opened), and comparison table. The main content scrolls so the graph and table can be reached. One toolbar row: **הצג ערכי תקציב** (off by default), assistant-type filter, **חודשי**/**מצטבר** (default **חודשי**), comparison-pair toggles (when budget is on), **הצג גרף**, and a single **כסף**/**משרות** switch (default כסף) that drives both the table and the chart. On open, both dropdowns default to the last available Meitar month in that year, else the last salary month, else the first month of the year. A stored user month from the last 24 hours overrides that default. Each dropdown also has **הכל**. **חודש תחולה** lists only the effective months that exist in Meitar data for the selected **חודש חישוב**, or every effective month in the data when **חודש חישוב** is **הכל**. If the current effective month is not in that list, it moves to the calculation month when that pair exists, else the last available effective month, else **הכל**. Salary and budget follow **חודש תחולה**, and **הכל** there sums the hub months. Meitar income includes a row when its calc month and effective month match the two dropdowns; **הכל** on either dropdown includes every month on that side. Kindergarten CHESHBONIT income uses invoice `total_due`; when **חודש חישוב** is **הכל**, the latest calc-month invoice is kept per effective month and topic. The user’s **חודשי**/**מצטבר** choice for that hub and year is stored in `assist_schema.user_screen_prefs` for 24 hours. The FTE table columns are **משרות תקציב** (when budget is on), **שעות תקציב**, **משרות שכר**, **שעות שכר**, **משרות שהתקבלו**, **שעות שהתקבלו**, **הפרש משרות** (received − salary), **הפרש שעות** (received hours − salary hours), and when budget is on **הפרש שעות תקציב** (salary hours − budget hours) plus **הפרש שכר** (salary − budget). Hours are weekly. Salary hours = salary FTE × that month’s effective full-position hours for the logged-in municipality (override, else shared year default). Received hours convert the same paid Meitar units as received FTE (`weekly_hours` as-is; topic 502 monthly hours ÷ weeks per month; position topics × full-position hours; topic `019` uses overlapping `kindergarden_help` entitlement hours). Received FTE comes from live `comparison-totals` (paid MUTAVIM/MUCARIM `unit_count` converted by topic `unit_type`; `kindergarden_help` topics other than `019` then multiply by the kindergarten study-day factor; topic `019` uses overlapping `kindergarden_help` entitlement `position_percentage`). Assistant-type filter scopes KPI cards, table, and chart together. **הכנסה צפויה** = salary expenses × assistant-type `ministry_participation_pct` / 100 — shown on KPI cards, comparison table, and as an extra money-mode chart line. Money table/KPI column order: שכר → הכנסה צפויה → הכנסה → הפרש מצפי (הכנסה − צפויה) → מימון עירוני (שכר − הכנסה). The two difference columns use a darker background than the amount columns. KPI cards stay money-only. Click **לא ממופה** opens a modal of unmapped salary departments and Meitar topics for the selected period. A salary department with extra assistant types expands to those types (default plus extras; seeded: גננת and עוזרת גננת under the kindergarten department). Money and positions share that tree: a type with more than one topic that has a non-zero amount or non-zero received FTE expands again into topic lines. Topic lines on כסף show Meitar amount only; topic lines on משרות show received FTE and received weekly hours only. Parent rows sum their children. Active locality comparison splits appear as their own rows when the type filter is **הכל**, with those amounts subtracted from the standard type rows. Chart series stay per assistant type. Budget/entitlements/assistants are **composed read-only** views; salaries/Meitar reuse existing screens with `?fromGregorianYear=`. Stitch: for each month of Y, take the last non-deleted yearly budget of the Hebrew year covering that month (typically Jan–Aug from the school year that started Sep Y−1, Sep–Dec from the school year that started Sep Y). Missing budget → zeros + warning; open (unlocked) last version is used and flagged **טרם ננעל**. Data: `GET api/gregorian-years/{year}/hub-summary` + `GET api/gregorian-years/{year}/budget` for the panel.
- **Gregorian budget** (`GregorianBudget.razor`, `/gregorian/{Year}/budget`): read-only **תקציב** view (year + Jan–Dec month lines) with links to contributing school-year budgets. Vs-budget summary lives on the Gregorian year hub. `GET api/gregorian-years/{year}/budget`.
- **Gregorian entitlements / assistants**: overlap lists (`/gregorian/{Year}/entitlements`, `/gregorian/{Year}/assistants`) with a school-year column and `EntityFocusLink` into the operational screens. No create/edit/upload.
- **Year management hub** (`YearManagement.razor`, `/year/{YearId}`): displays the year name and clickable summary cards — **סייעות**, **זכאויות**, **תקציב**, **שכר**, **מיתר**, **בתי ספר וגנים** — in one compact row. Below the cards: **ניתוח נתונים** panel (`BudgetVsSummaryPanel`) over Hebrew-year months (typically Sep–Aug), same toolbar/chart/table behavior as the Gregorian hub (chart starts collapsed; the main content scrolls so the graph and table can be reached) (income-vs-expenses default; **חודש חישוב** and **חודש תחולה** dropdowns default to the last available Meitar month, else last salary month, else the first month of the year, and a stored user month from the last 24 hours overrides that default; each includes **הכל**; **חודש תחולה** lists only effective months that exist in Meitar data for the selected calculation month; **חודשי** default; last user month and series mode stored per user for 24 hours; single toolbar with budget toggle, assistant-type filter, series toggle, and one **כסף**/**משרות** switch; filter applies to KPI cards + table + chart; **לא ממופה** drill-down; expandable salary-department groups and Meitar topic lines on both the money and positions tables; active locality comparison splits appear as their own rows when the type filter is **הכל**, with those amounts subtracted from the standard type rows). The hub shows a compact **שעות משרה מלאה** control for the effective hours, with save for a municipality override and clear back to the shared year default. The FTE table includes weekly hours beside each משרות column: **שעות תקציב** from stored budget hours, **שעות שכר** = salary FTE × those effective hours, **שעות שהתקבלו** from the same paid Meitar units as **משרות שהתקבלו** (עזר גן / עוזרת גננת topics other than `019` use the kindergarten study-day factor then × full-position hours; topic `019` uses overlapping `kindergarden_help` entitlement hours; topic 502 monthly hours ÷ weeks per month). **הפרש משרות** (received − salary) and **הפרש שעות** (received hours − salary hours). משרות and hours values in this table are shown to 2 decimal places. Parent rows sum their children. Context buttons: institutional entitlements upload, **העלאת סייעות כיתתיות** (`ClassAssistantEntitlementUploadModal` → expands class rows into `class_help` entitlements), department map, and salary/Meitar summaries. Salary upload and Meitar retrieve live on `/salaries` and `/meitar-data` respectively. Data: `GET api/years/{id}/hub-summary` + `GET api/yearly-budgets?yearId=` for the panel.
- **Org units / year roster + calendar** (`OrgUnits.razor`, `/year/{YearId}/org-units`): institutions for that Hebrew year (name/symbol/type/level/special-ed) plus inline calendar fields (ימי לימוד בשבוע, שעות שבועיות, יום לימודים ארוך) with bulk **שמור**. Summary cards count the current name/symbol search by school level: **סה"כ מוסדות חינוך**, **גן**, **יסודי**, **חטיבה**, **חטיבה עליונה** (kindergartens count as גן even when `school_level` is empty). Clicking a level card sets the type/level filter and highlights that card; clicking it again, or clicking **סה"כ מוסדות חינוך**, clears the type and level filters. A record-count line shows `מציג X מתוך Y רשומות` for the current filter. Filters: name/symbol, type, school level. Clicking a row opens a read-only modal of that institute’s active last-version entitlements for the year (`GET api/entitlements?yearId=`); calendar inputs and action buttons do not open the modal. Empty year can **copy from previous** or **upload Excel/CSV once**. Entry from year hub or main dashboard. Legacy `/year/{YearId}/institution-year-settings` redirects here. `GET/POST/PUT api/org-units?yearId=`, `GET copy-status`, `POST copy-from-previous`, `POST upload/preview` + `upload`, `PUT api/institution-year-settings` for calendar save. SQL: `add-institution-year-roster.sql`, `merge-orgunits-calendar-settings.sql`.
- **Year Elements hub** (`YearElements.razor`, `/year-elements`): shared admin multi-tab screen for year-scoped configuration (tabs: class assistant budget hours, hour monetary value, full-position hours, study days per month). Menu item **ניהול שנה**.
- **Salaries view** (`Salaries.razor`, `/salaries`): read-only salary table with **העלאת קובץ שכר** context button (`SalaryUploadModal`; uses `yearmanagement_salary_upload` when opened via `?fromYear=`, else `maindashboard_salary_upload`). Period buttons are at the top of the page and show abbreviated month names without amounts. From the school-year hub (`?fromYear=`), months are that Hebrew year (typically Sept–Aug). From the gregorian hub (`?fromGregorianYear=`), months are Jan–Dec of that calendar year (no Hebrew-year dropdown; back returns to `/gregorian/{Year}`). From the main dashboard, a Hebrew-year dropdown appears above the buttons. Summary cards follow the active filters and include משרות (sum of position percent / 100). The person filter matches name, national ID, or person id. The salary-issue modal shows person, pay, then the remaining fields, with the note last, and does not show the mapped assistant type.
- **Salary month summary** (`SalaryMonthSummary.razor`, `/salaries/month-summary`): debug comparison of all salary payments vs last locked budget. Month buttons follow the same range as salaries (`GET api/salary-month-summaries/for-year?yearId=` or `for-gregorian-year?year=`). From `?fromGregorianYear=`, months are Jan–Dec.
- **Salary anomalies** (`SalaryAnomalies.razor`, `/salaries/anomalies`): debug investigation list with status/notes.
- **Salary department mappings** (`SalaryDepartmentMappings.razor`, `/salary-department-mappings`): tenant payroll department → assistant type, plus locality comparison splits (name, department, institute symbol, active). An active split department counts as mapped.
- **Meitar data** (`MeitarData.razor`, `/meitar-data`): MUTAVIM / MUCARIM / SHARATIM / CHESHBONIT / GY003 / GY019 / GY033 tabs. Summary cards follow the active client filters. **שליפת נתוני מיתר** context button (`MeitarRetrieveModal`; `yearmanagement_meitar_retrieve` when `?fromYear=`, else `maindashboard_meitar_retrieve`). Month buttons match salaries. From `?fromGregorianYear=`, months are Jan–Dec (no Hebrew-year dropdown; back to `/gregorian/{Year}`). From main dashboard, Hebrew-year dropdown + calc/effective date filter. MUCARIM match-count modal: click a linked entitlement to open `/year/{YearId}/entitlements?focusId=`; **הצג במסך הזכאויות** filters entitlements to the shown ids. Return query (`tab`, `periodYear`/`periodMonth`, filters, `openMucarimId`) restores the modal after entitlements back.
- **Meitar month summary** (`MeitarMonthSummary.razor`, `/meitar-data/month-summary`): debug Meitar income vs last locked budget.
- **Assistants** (`Assistants.razor`, `/year/{YearId}/assistants`): person CRUD for the logged-in authority. Table IDs elsewhere (salaries, salary anomalies, entitlement allocations) link here via `EntityFocusLink` (`?focusId={persons.id}`), which selects and scrolls to that row. Selecting a person opens a resizable bottom dock with tabs **הקצאות** (allocations for the year; view button navigates to `/year/{YearId}/entitlements?focusId={entitlementId}&allocationFocusId={allocationId}`) and **היסטוריית שכר** (matched salary rows for school-year months via `GET api/persons/{id}/salaries`).
- **Entitlements** (`Entitlements.razor`, `/year/{YearId}/entitlements`): combined personal + institutional entitlements for the year. Summary: total + allocated %, plus one wide card with all assistant-type counts and allocated %. Table includes **סוג מוסד** (גן / יסודי / תיכון); class name, pupil name, ID, and class classification appear on the **פרטי זכאות** dock tab (default). The dock is height-resizable. Supports deep links `?focusId={entitlementId}` (selects, opens the dock, and scrolls to the row) and `?allocationFocusId={allocationId}` (opens allocations tab and scrolls to the allocation row). `?ids=` limits the table to those entitlement ids. `?returnTo=/meitar-data?...` makes back return to Meitar instead of the year hub. Context button **העלאת אישורי סייעות** (`PersonalEntitlementUploadModal`) imports Ministry approval PDFs/Excel that may mix personal (`student_help`), school-help (`school_help`), and personal cancellations (PDF convert → optional download → upsert/cancel + orphan review for types present as approvals). Context button **העלאת סייעות כיתתיות** (`ClassAssistantEntitlementUploadModal`) expands the class-assistants Excel into `class_help` entitlements. Context button **זכאויות לסייעת שניה** (`SecondHelpEntitlementsModal`) grants/cancels `second_help` entitlements per active kindergarten via a dual-pane pick list. Context button for עזר גן (`KindergardenHelpEntitlementsModal`) grants/cancels `kindergarden_help` entitlements the same way; FTE comes from kindergarten study days.
- **Org units** (`OrgUnits.razor`, `/year/{YearId}/org-units`): year-scoped institution roster + calendar grid; opened from the year hub or main dashboard (`?fromDashboard=1`). `/org-units` redirects to the current Hebrew year (bookmark safety). Side menu item deactivated. Clickable summary cards by school level (kindergartens as גן) filter the roster, with a filtered record count and a row-click entitlements modal.
- **Yearly budget** (`YearlyBudget.razor`, `/year/{YearId}/yearly-budget`): versioned yearly budget by assistant type, with equal monthly split and **חשב תקציב** on open versions. **תקציב** view only (year + month lines). Vs-budget summary (`yearly_budget_comparisons` chart/table) lives on the school-year hub. Context button **חשב סיכומים מחדש** force-rebuilds salary and Meitar month summaries for the Hebrew year (current mappings) and refreshes comparisons for the hub panel.

**System admin (not year-scoped operational data):**

- **הגדרות מערכת** (`SystemData.razor`, `/system-data`) — shared reference (attributes, assistant types, Hebrew years CRUD, etc.)
- **Year Elements** (`YearElements.razor`, `/year-elements`) — year-dependent shared rates (not System Data)
- Legacy redirects: `/assistant-types`, `/hebrew-years` → system-data tabs

## Session context

When the hub loads, it stores the selected year in session via `POST api/session/property`:

| Key | Value |
|-----|-------|
| `SelectedYearId` | `{YearId}` |
| `SelectedYearName` | Hebrew year name from `GET api/years/{YearId}` |

Downstream pages should read year from the route parameter `{YearId}` and/or session — not from client-supplied body fields.

## API

| Endpoint | Purpose |
|----------|---------|
| `GET api/years/context` | Dashboard: current year, previous year, all years |
| `GET api/gregorian-years/context` | Dashboard: current/previous/all Gregorian years derived from Hebrew year dates |
| `GET api/gregorian-years/{year}/hub-summary` | Treasurer hub KPIs + five card values for calendar year Jan–Dec, including last Meitar period |
| `GET api/gregorian-years/{year}/budget` | Stitched month details + comparisons from contributing school-year last budgets |
| `GET api/gregorian-years/{year}/entitlements` | Last-version entitlements overlapping Jan–Dec |
| `GET api/gregorian-years/{year}/assistants` | Persons with an active allocation overlapping Jan–Dec |
| `GET api/years/{id}` | Single year lookup (name + dates + flags) |
| `GET api/years/{id}/hub-summary` | Year hub cards: assistant count, entitlement count + allocated %, last budget totals/version, salary YTD + last uploaded month, Meitar imported-month count + last Meitar period |
| `GET api/years/admin` | System admin: all Hebrew years |
| `PUT api/years/{id}` | System admin: update year dates and flags |
| `GET api/assistant-types` | Active assistant types (optional `includeInactive`) |
| `POST/PUT api/assistant-types` | System admin: manage assistant types |
| `GET api/org-units?yearId=&type=` | Year roster institutions including calendar fields (days/hours/יוח״א) |
| `POST/PUT api/org-units?yearId=` | Create/update institution in year roster |
| `PUT api/org-units/{id}/remove-from-year?yearId=` | Remove institution from year roster |
| `GET api/org-units/copy-status?yearId=` | Whether copy-from-previous is allowed |
| `POST api/org-units/copy-from-previous?yearId=` | Clone previous year’s roster into empty year |
| `POST api/org-units/upload/preview` | Preview Excel/CSV headers for first-time roster upload |
| `POST api/org-units/upload?yearId=` | First-time roster upload (empty year only) |
| `PUT api/institution-year-settings` | Bulk update calendar fields for institutions already in the year roster |
| `GET api/entitlements?yearId=&kind=` | List entitlements (institutional or personal) |
| `GET api/entitlements/{id}` | Single entitlement |
| `POST api/entitlements` | Create entitlement |
| `PUT api/entitlements/{id}` | Update entitlement |
| `PUT api/entitlements/{id}/deactivate` | Soft-delete entitlement |
| `PUT api/entitlements/{id}/resolve-validity` | Fix/approve an invalid entitlement (required reason text); `missing_institution` may link existing or create external institution + locality |
| `POST api/personalapprovalspdf/convert` | Personal approvals PDF → Excel (`contentBase64`); no DB writes |
| `GET api/persons` | List persons for tenant (latest snapshot each) |
| `GET api/persons/search?term=` | Search by name or national ID |
| `GET api/persons/{id}` | Person snapshot (details + address + phones) |
| `GET api/persons/{id}/history` | Detail version history |
| `GET api/persons/phone-types` | Shared phone type lookup |
| `POST api/persons` | Create person |
| `PUT api/persons/{id}` | Update person (creates new detail version when needed) |
| `POST api/personsfileupload/preview` | Preview Excel/CSV headers + suggested field mappings |
| `POST api/personsfileupload/upload` | Import persons (create new; skip existing IDs) |
| `GET api/salaryfileupload/period-exists` | Check if salary data exists for period |
| `GET/PUT api/salaryfileupload/mapping` | Entity-level salary column map |
| `POST api/salaryfileupload/preview` | Preview salary file headers + mappings |
| `POST api/salaryfileupload/upload` | Import salaries for period (optional replace) |
| `GET api/salaries?year=&month=` | List salary rows for view screen |
| `GET api/salaries/month-totals?fromYear=&fromMonth=&toYear=&toMonth=` | Grouped salary sums per calendar period (max 24 months) |
| `GET/POST/PUT api/salary-department-mappings` | Tenant salary department → assistant type |
| `GET/POST/PUT api/locality-comparison-splits` | Tenant comparison split (department + institute symbol) |
| `GET api/locality-comparison-splits/hub-totals` | Year-hub split totals used to peel a split row from standard type rows |
| `GET api/salary-month-summaries?year=&month=` | Salary vs locked budget summary (latest process) |
| `GET api/salary-month-summaries/for-year?yearId=` | Latest-process salary summary lines for every month in a Hebrew year |
| `GET api/salary-month-summaries/for-gregorian-year?year=` | Same, for Jan–Dec of a calendar year |
| `GET api/salary-anomalies?year=&month=` | Salary anomaly details |
| `PUT api/salary-anomalies/{id}/status` | Update anomaly status + notes |
| `GET api/statuses?object=` | Shared statuses |
| `GET api/meitar-month-summaries?year=&month=` | Meitar vs locked budget summary (latest process) |
| `GET api/meitardata/mucarim?year=&month=&dateField=` | Stored MUCARIM rows for period (MUCARIM tab on `/meitar-data`; includes `ActiveMatchCount`) |
| `GET api/meitardata/gy003?year=&month=&dateField=` | Stored GY003 rows for period (GY003 tab on `/meitar-data`) |
| `GET api/meitardata/gy019?year=&month=&dateField=` | Stored GY019 rows for period (GY019 tab on `/meitar-data`) |
| `GET api/meitardata/gy033?year=&month=&dateField=` | Stored GY033 rows for period (GY033 tab on `/meitar-data`) |
| `GET api/meitar-mucarim-entitlement-matches?year=&month=` | Active MUCARIM↔entitlement matches for retrieve period |
| `GET api/meitar-mucarim-entitlement-matches/by-entitlement/{id}` | Active MUCARIM matches for one entitlement |
| `POST api/meitar-mucarim-entitlement-matches/recheck?year=&month=` | Disable/recreate MUCARIM entitlement matches for period |
| `POST api/meitar-mucarim-entitlement-matches/recheck-entitlement/{id}` | Disable/recreate MUCARIM matches for one entitlement |
| `GET api/yearly-budgets?yearId=` | Last yearly budget for year (includes `Comparisons`), or empty shell if none |
| `GET api/yearly-budgets/{id}` | Specific budget version |
| `PUT api/yearly-budgets/{id}` | Save open budget (year lines; months re-split) |
| `POST api/yearly-budgets/{id}/calculate` | Calculate amounts from the existing hours path; for `class_help`, `medical_help`, and `integration_help` write FTE = sum of entitlement position ratios and Hours = sum of entitlement hours |
| `POST api/yearly-budgets/{id}/recalculate-summaries` | Force-rebuild salary + Meitar month summaries for the Hebrew year, then refresh version comparisons |
| `PUT api/yearly-budgets/{id}/lock` | Lock open version |
| `POST api/yearly-budgets/new-version?yearId=` | Create first version (0) or next from locked last |
| `PUT api/yearly-budgets/{id}/delete` | Soft-delete version |
| `GET api/class-assistant-budget-hours?yearId=` | Shared class assistant pricing matrix for a Hebrew year (hours + participation % per school level × classification) |
| `PUT api/class-assistant-budget-hours` | Upsert pricing records for a year |
| `GET api/budget-hour-values?yearId=` | Shared monetary hour value for a Hebrew year |
| `PUT api/budget-hour-values` | Upsert hour value for a year |
| `GET api/full-position-hours?yearId=` | Shared full-position hours, weeks per month, and kindergarten-help six-day extra percent for a Hebrew year |
| `GET api/full-position-hours/resolved?yearId=` | Effective full-position hours for the logged-in municipality (override, else shared year default) |
| `PUT/DELETE api/full-position-hours/override?yearId=` | Save or clear the municipality hours override and rebuild salary month summaries |
| `PUT api/full-position-hours` | Upsert those year values; saving restores last-version `second_help` entitlements to type hours and recalculates last-version `kindergarden_help` entitlements |
| `GET api/hebrew-year-month-study-days?yearId=` | Shared study days per Gregorian month in a Hebrew year |
| `PUT api/hebrew-year-month-study-days` | Upsert study days for months in a year |

## Security actions

Run SQL scripts in order (see below). After running SQL, refresh the security cache (roles screen or API restart).

| Screen | PageName | Page action | Button actions |
|--------|----------|-------------|----------------|
| Main dashboard | `maindashboard` | (page access not enforced) | `maindashboard_salary_upload`, `maindashboard_salaries_view`, `maindashboard_salary_dept_map`, `maindashboard_org_units`, `maindashboard_ai_chat` |
| AI chat | `ai_chat` | `ai_chat_page_action` | `ai_chat_send`, `ai_chat_clear`, `ai_chat_back` |
| Gregorian hub | `gregorian` | `gregorian_page_action` | `gregorian_back`, `gregorian_assistants`, `gregorian_entitlements`, `gregorian_budget`, `gregorian_salaries_view`, `gregorian_meitar_view`, `gregorian_salary_month_summary`, `gregorian_salary_anomalies`, `gregorian_meitar_month_summary` |
| Gregorian budget | `gregorian_budget` | `gregorian_budget_page_action` | `gregorian_budget_back`, `gregorian_budget_refresh` |
| Gregorian entitlements | `gregorian_entitlements` | `gregorian_entitlements_page_action` | `gregorian_entitlements_back`, `gregorian_entitlements_refresh` |
| Gregorian assistants | `gregorian_assistants` | `gregorian_assistants_page_action` | `gregorian_assistants_back`, `gregorian_assistants_refresh` |
| Year hub | `yearmanagement` | `yearmanagement_page_action` | `yearmanagement_back`, `yearmanagement_assistants`, `yearmanagement_entitlements`, `yearmanagement_yearly_budget`, `yearmanagement_org_units`, `yearmanagement_salary_upload`, `yearmanagement_entitlements_upload`, `yearmanagement_class_assistants_upload`, `yearmanagement_salaries_view`, `yearmanagement_salary_dept_map`, `yearmanagement_salary_month_summary`, `yearmanagement_salary_anomalies`, `yearmanagement_meitar_month_summary`, `yearmanagement_full_position_hours_save` |
| Salaries view | `salaries` | `salaries_page_action` | `salaries_back`, `salaries_refresh`, `salaries_month_summary`, `salaries_anomalies` |
| Salary month summary | `salary_month_summary` | `salary_month_summary_page_action` | `salary_month_summary_back`, `salary_month_summary_refresh` |
| Salary anomalies | `salary_anomalies` | `salary_anomalies_page_action` | `salary_anomalies_back`, `salary_anomalies_refresh`, `salary_anomalies_status` |
| Salary department map | `salary_dept_map` | `salary_dept_map_page_action` | `salary_dept_map_back`, `salary_dept_map_refresh`, `salary_dept_map_save` |
| Meitar data | `meitardata` | `meitardata_page_action` | `meitardata_back`, `meitardata_refresh`, `meitardata_month_summary` |
| Meitar month summary | `meitar_month_summary` | `meitar_month_summary_page_action` | `meitar_month_summary_back`, `meitar_month_summary_refresh` |
| Assistants | `assistants` | `assistants_page_action` | `assistants_back`, `assistants_refresh`, `assistants_add`, `assistants_upload`, `assistants_view_details`, `assistants_edit`, `assistants_view_history` |
| Entitlements | `entitlements` | `entitlements_page_action` | back, refresh, add, edit, deactivate, allocations, `entitlements_personal_upload`, `entitlements_class_assistants_upload`, `entitlements_second_help` |
| Yearly budget | `yearly_budget` | `yearly_budget_page_action` | `yearly_budget_back`, `yearly_budget_refresh`, `yearly_budget_calculate`, `yearly_budget_recalculate_summaries`, `yearly_budget_save`, `yearly_budget_lock`, `yearly_budget_new_version`, `yearly_budget_delete` |
| Year Elements | `year_elements` | `year_elements_page_action` | `year_elements_back`, `year_elements_refresh`, `year_elements_class_hours_save`, `year_elements_hour_value_save`, `year_elements_full_position_hours_save`, `year_elements_study_days_save` |
| Org units | `org_units` | `org_units_page_action` | back, refresh, add, edit, deactivate (remove-from-year), `org_units_copy_from_previous`, `org_units_upload`, `org_units_save_calendar` |
| Assistant types | `assistant_types` | `assistant_types_page_action` | back, refresh, add, edit |
| Hebrew years | `hebrew_years` | `hebrew_years_page_action` | back, refresh, edit |

- Pages inherit `SecurePageBase` with default `EnforcePageAccess => true`.
- Hub cards and back buttons use `SecureButton` with `HideIfNoAccess="true"` where appropriate.

## SQL scripts (run order)

After user-management scripts:

1. `PetelAssistants/SQL/add-persons.sql`
2. `PetelAssistants/SQL/add-persons-actions.sql`
3. `PetelAssistants/SQL/add-persons-upload-action.sql` — Excel upload button (`assistants_upload`)
4. `PetelAssistants/SQL/add-assistants-view-details-action.sql` — view details button (`assistants_view_details`)
5. `PetelAssistants/SQL/add-entitlements-foundation.sql` — Hebrew year column fix, assistant types, org hierarchy
6. `PetelAssistants/SQL/add-entitlements.sql` — entitlements table
7. `PetelAssistants/SQL/add-entitlements-actions.sql` — security actions + menu items
8. `PetelAssistants/SQL/add-year-org-units-nav.sql` — year hub card action (`yearmanagement_org_units`; also seeded by `add-institution-year-roster.sql`)
9. `PetelAssistants/SQL/add-salary-upload.sql` — salary tables + upload buttons
10. `PetelAssistants/SQL/add-salaries-view-actions.sql` — salary view screen + nav buttons
11. `PetelAssistants/SQL/add-yearly-budget.sql` — yearly budget tables
12. `PetelAssistants/SQL/add-yearly-budget-actions.sql` — yearly budget page + hub card actions
13. `PetelAssistants/SQL/add-class-assistant-budget-hours.sql` — shared rates table, Year Elements menu/actions, `yearly_budget_calculate`
14. `PetelAssistants/SQL/add-class-assistant-budget-hours-participation.sql` — `ministry_participation_pct` field on each year/school_level/classification record
15. `PetelAssistants/SQL/seed-class-assistant-budget-hours-tashpu.sql` — optional seed for תשפו (5 MoE columns × participation %)
15a. `PetelAssistants/SQL/seed-class-assistant-budget-hours-tashpaz.sql` — optional seed for תשפז (same values as תשפו)
15b. `PetelAssistants/SQL/add-school-levels-middle-upper-special-rates.sql` — `middle`/`upper` levels; rate key includes `is_special_education`; migrate `high_school`→`upper`
15c. `PetelAssistants/SQL/add-class-assistants-entitlement-upload-action.sql` — year hub button `yearmanagement_class_assistants_upload`
16. `PetelAssistants/SQL/add-budget-hour-value.sql` — shared `budget_hour_values` + `year_elements_hour_value_save`
16a. `PetelAssistants/SQL/add-full-position-hours.sql` — shared `full_position_hours` + `year_elements_full_position_hours_save`; entitlement `position_percentage` stored as 0–1 ratio. `add-meitar-topic-unit-type.sql` adds `weeks_per_month` (default 4). `add-second-help-six-day-pct.sql` widens entitlement/budget FTE columns to 4 decimals. `rename-six-day-pct-to-kindergarden-help.sql` stores the six-day extra percent as `kindergarden_help_six_day_extra_pct` (default 17.85).
17. `PetelAssistants/SQL/add-personal-approvals-pdf-action.sql` — PDF convert action (`entitlements_personal_approvals_pdf`)
18. `PetelAssistants/SQL/add-personal-entitlement-upload.sql` — personal entitlement upload (`entitlements_personal_upload` + mappings table)
18a. `PetelAssistants/SQL/add-second-help-entitlements-action.sql` — `entitlements_second_help` pick-list button
19. `PetelAssistants/SQL/add-entitlement-validity.sql` — entitlement `is_valid` / source snapshot + `entitlements_resolve_invalid`
19a. `PetelAssistants/SQL/add-entitlement-approval-date.sql` — `entitlements.approval_date` (Ministry letter date)
20. `PetelAssistants/SQL/add-maindashboard-org-units.sql` — dashboard org-units action (`maindashboard_org_units`; also ensured by `merge-orgunits-calendar-settings.sql`)
21. `PetelAssistants/SQL/add-monthly-ops.sql` — statuses, department mapping, Meitar topic→type, month summaries, salary anomalies + debug screen actions
22. `PetelAssistants/SQL/add-meitar-mucarim-retrieve.sql` — `meitar_mucarim` table + best-effort tracking columns on `meitar_retrieve_processes` (MUCARIM pulled alongside MUTAVIM, viewable via a tab on `/meitar-data`)
22a. `PetelAssistants/SQL/add-meitar-mucarim-entitlement-matches.sql` — MUCARIM↔entitlement match process/match tables + recheck actions
22b. `PetelAssistants/SQL/add-meitar-topics-match-by-percent.sql` — `meitar_topics.match_by_percent` (seeded on for 171/361)
22d. `PetelAssistants/SQL/add-meitar-topic-unit-type.sql` — `meitar_topics.unit_type` and `full_position_hours.weeks_per_month`
22e. `PetelAssistants/SQL/add-second-help-six-day-pct.sql` — entitlement `position_percentage`, yearly-budget FTE, and MUCARIM units-check values widened to 4 decimals
22f. `PetelAssistants/SQL/rename-six-day-pct-to-kindergarden-help.sql` — `full_position_hours.kindergarden_help_six_day_extra_pct` (default 17.85)
22c. `PetelAssistants/SQL/add-salary-department-mapping-types.sql` — extra assistant types per salary-department mapping; גננת and עוזרת גננת on active kindergarden_main mappings; drops `assistant_types.rollup_to_assistant_type_id`
23. `PetelAssistants/SQL/add-yearly-budget-comparisons.sql` — per-budget-version salary/Meitar comparison table (`yearly_budget_comparisons`)
24. `PetelAssistants/SQL/add-yearly-budget-recalculate-summaries-action.sql` — budget-screen button (`yearly_budget_recalculate_summaries`)
25. `PetelAssistants/SQL/add-gregorian-year-actions.sql` — calendar-year hub + child screens
26. `PetelAssistants/SQL/add-daily-hours-unit.sql` — allow `daily` on entitlements / allocations `hours_unit`
27. `PetelAssistants/SQL/add-institution-year-settings.sql` — per-institution year calendar table (+ legacy hub action; UI now on OrgUnits)
28. `PetelAssistants/SQL/add-hebrew-year-month-study-days.sql` — shared study days per month + Year Elements save action
29. `PetelAssistants/SQL/add-institution-year-roster.sql` — year-scoped name/symbol/type/level on roster + copy/upload actions
30. `PetelAssistants/SQL/merge-orgunits-calendar-settings.sql` — `org_units_save_calendar` + restore dashboard org-units entry (calendar UI on OrgUnits)
31. `PetelAssistants/SQL/add-ai-chat.sql` — AI chat page/menu actions (`ai_chat_*`, `maindashboard_ai_chat`)
32. `PetelAssistants/SQL/add-user-screen-prefs.sql` — per-user year-hub month and series mode (`user_screen_prefs`, 24 hours)
33. `PetelAssistants/SQL/add-locality-comparison-splits.sql` — tenant comparison splits (`locality_comparison_splits`)
34. `PetelAssistants/SQL/add-assistant-type-position-hours.sql` — fill empty `assistant_types.position_hours` with 42.50
35. `PetelAssistants/SQL/add-entity-full-position-hours.sql` — municipality override of full-position hours per Hebrew year
36. `PetelAssistants/SQL/add-meitar-gy-retrieve.sql` — `meitar_gy003` / `meitar_gy019` / `meitar_gy033` tables + best-effort tracking columns on `meitar_retrieve_processes`

## Files

| File | Route |
|------|-------|
| `MainDashboard.razor` | `/maindashboard` |
| `AiChat.razor` | `/ai-chat` |
| `GregorianYearManagement.razor` | `/gregorian/{Year:int}` |
| `GregorianBudget.razor` | `/gregorian/{Year:int}/budget` |
| `GregorianEntitlements.razor` | `/gregorian/{Year:int}/entitlements` |
| `GregorianAssistants.razor` | `/gregorian/{Year:int}/assistants` |
| `YearManagement.razor` | `/year/{YearId:int}` |
| `YearElements.razor` | `/year-elements` |
| `YearElementsTabs/YearElementsClassAssistantHoursTab.razor` | (tab under year-elements) |
| `YearElementsTabs/YearElementsHourValueTab.razor` | (tab under year-elements) |
| `YearElementsTabs/YearElementsStudyDaysTab.razor` | (tab under year-elements) |
| `SalaryUploadModal.razor` | (modal from dashboard / year hub) |
| `EntitlementUploadModal.razor` | (modal from year hub — institutional entitlements) |
| `ClassAssistantEntitlementUploadModal.razor` | (modal from year hub — סייעות כיתתיות Excel) |
| `Salaries.razor` | `/salaries` |
| `SalaryMonthSummary.razor` | `/salaries/month-summary` |
| `SalaryAnomalies.razor` | `/salaries/anomalies` |
| `SalaryDepartmentMappings.razor` | `/salary-department-mappings` |
| `MeitarData.razor` | `/meitar-data` |
| `MeitarMonthSummary.razor` | `/meitar-data/month-summary` |
| `Assistants.razor` | `/year/{YearId:int}/assistants` |
| `Entitlements.razor` | `/year/{YearId:int}/entitlements` |
| `PersonalEntitlementUploadModal.razor` | (modal from entitlements — assistant approvals PDF/Excel upload) |
| `YearlyBudget.razor` | `/year/{YearId:int}/yearly-budget` |
| `OrgUnits.razor` | `/org-units`, `/year/{YearId:int}/org-units` (also redirects `/year/{YearId}/institution-year-settings`) |
| `AssistantTypes.razor` | `/assistant-types` |
| `HebrewYears.razor` | `/hebrew-years` |

## Adding features under a year

1. Keep `{YearId}` in the route.
2. Scope data by `session.EntityId` (tenant) and the selected year.
3. Add page + button actions to SQL (follow `add-entitlements-actions.sql` pattern).
4. Use `SecurePageBase` + `SecureButton` per existing pages.

## Adding shared year elements

1. Add a tab under `/year-elements` (not System Data).
2. Store rates in `shared_schema` keyed by `hebrew_year_id` (no `entity_id`).
3. Add security actions `year_elements_*` and document in domain + this file.
4. Wire tenant calculate/budget logic to read those shared rates.

Assistant-to-entitlement assignments (year-scoped assistant registration) are planned as a follow-on feature.
