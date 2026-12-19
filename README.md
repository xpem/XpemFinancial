# XpemFinancial

An offline-first personal finance app for Android, built with **.NET MAUI**. The UI is in Brazilian Portuguese.

## The problem

Tracking personal money breaks down when the app needs a connection to record an expense, when installments and monthly bills have to be typed one by one, and when each device shows a different balance.

XpemFinancial records everything locally first, generates future installments and recurring entries on its own, and synchronizes with a server whenever the network is available.

## Features

- **Transactions:** income, expenses, transfers between accounts and balance adjustments, with category and notes.
- **Installments and recurrence:** split purchases and monthly rules generate future occurrences. Recurring entries can be edited for one occurrence, this and future ones, or all of them.
- **Multiple accounts:** checking, savings and benefit accounts (meal or fuel vouchers), viewed together or one at a time.
- **Categories:** system defaults plus your own, with subcategories and income/expense types.
- **Charts:** monthly and annual views, cumulative values and a top 10 expenses list.
- **Averages and projections:** median income and expense over the last 6 months, outlier highlighting, a 3-month projection and a "what if" scenario simulator.
- **Search and export:** filter by description, category, type or date range, and export to CSV.
- **Autocomplete:** descriptions are suggested from your own history.
- **Sign-in:** email and password or Google, with password recovery.

## Screenshots

<!--
Use fictitious data only: made-up names, e-mail, accounts and amounts.
Add the images to docs/screenshots/ and uncomment the table below.

| Dashboard | Transaction | Charts | Projections |
|---|---|---|---|
| ![Dashboard](docs/screenshots/dashboard.png) | ![Transaction](docs/screenshots/transaction.png) | ![Charts](docs/screenshots/charts.png) | ![Projections](docs/screenshots/projections.png) |
-->

_Screenshots coming soon. All data shown will be fictitious._

## Tech stack

| Area | Technology |
|---|---|
| App | .NET 10, .NET MAUI, XAML with source generation |
| UI pattern | MVVM with CommunityToolkit.Mvvm and CommunityToolkit.Maui |
| Local storage | SQLite with Entity Framework Core |
| Server communication | REST with JSON, bearer tokens and refresh tokens |
| Charts | Custom drawing with MAUI `GraphicsView` |
| Tests | xUnit, FsCheck, Moq, NSubstitute |
| CI/CD | Gitea Actions on a self-hosted runner |

## Architecture

The solution separates the UI from business rules and data access, so the core runs and is tested without a device or emulator.

```mermaid
flowchart TD
    App["XpemFinancial<br/>Views, ViewModels, background sync"] --> Services["Services<br/>business rules"]
    Services --> Repo["Repo<br/>EF Core + SQLite"]
    Services --> ApiRepo["ApiRepo<br/>HTTP client and session"]
    ApiRepo --> Repo
    Repo --> Model["Model<br/>entities and contracts"]
    ApiRepo --> Model
    ApiRepo -.->|REST| Api["Backend API<br/>separate repository"]
```

| Project | Responsibility |
|---|---|
| `XpemFinancial` | MAUI app: pages, view models, components and the sync service |
| `Services` | Transactions, accounts, categories, recurrence and user session |
| `Repo` | Database context and repositories |
| `ApiRepo` | API clients, token refresh and session state |
| `Model` | Entities, requests and responses |
| `Service.Tests` | Unit and property-based tests |

**Related project:** the backend API (`FinancialService`) lives in a separate repository and is not included here.

## Technical highlights

### Offline-first synchronization

- Writes go to SQLite first. Records waiting for the server are marked and retried by a background cycle that runs every 30 seconds, one cycle at a time.
- Transactions move through `Pending`, `Pushing` and `Synced` states, so a pull does not overwrite a record that is being sent. Records left in `Pushing` after a crash are reset.
- GUIDs generated on the device identify records across devices. Recurring occurrences use a **deterministic GUID** (SHA-256 of rule and date), so two devices generating the same month produce the same identity.
- Conflicts are resolved by last writer wins, based on the update timestamp.
- Incremental pulls use a cursor taken from server timestamps, which avoids missing records when a device clock is wrong. Transactions are pulled in pages.

### Session and security

- Expired access tokens are refreshed transparently. A semaphore prevents concurrent calls from spending the same rotating refresh token.
- When the refresh token is rejected, a circuit breaker stops authenticated requests until the user signs in again. Local data is kept.
- Signing in with a different account wipes the previous user's local data.
- Google OAuth is handled by the server; the app receives the session through a deep link.
- The API address and signing material are kept out of the repository and injected by the pipeline from secrets.

### Testing

The test project covers synchronization, transfers (including zero-sum invariants), category rules, chart calculations, recurrence editing and session expiry. Many of these are **property-based tests** with FsCheck, which check rules against generated inputs instead of a few fixed examples.

### Delivery

Merging a pull request into `master` builds a signed Android App Bundle and publishes it to the Google Play internal testing track.

### Known trade-offs

- The pipeline does not run the tests yet; they are run locally before merging.
- A local schema version change recreates the database instead of migrating it.

## Use of AI

**In the product:** none. Description autocomplete is a local database query, not a model.

**In development:** I used **Kiro**, **GitHub Copilot** and **Claude Code** for specifications and design, writing code, generating tests and reviewing code. The Kiro requirements, design and task files are versioned in [`.kiro/specs`](.kiro/specs).

## Running locally

### Prerequisites

- .NET 10 SDK
- MAUI Android workload: `dotnet workload install maui-android`
- Android SDK with an emulator or a physical device (Android 7.0 or later)
- A compatible backend API to sign in and synchronize (not part of this repository)

### 1. Create the API configuration

The file `ApiRepo/ApiKeys.cs` is ignored by Git and is required to compile, including the tests:

```csharp
namespace ApiRepo
{
    internal static class ApiKeys
    {
        public const string ApiAddress = "https://your-api.example.com";
    }
}
```

Google sign-in does not use this value: its start URL is set in `XpemFinancial/VMs/SignInVM.cs`.

### 2. Run the tests

No backend or device is needed:

```bash
dotnet test Service.Tests/Service.Tests.csproj
```

Tests that depend on the backend source code are excluded from compilation.

### 3. Run the app

```bash
dotnet build XpemFinancial/XpemFinancial.csproj -t:Run -f net10.0-android
```

The project also declares Windows, iOS and Mac Catalyst targets. Android is the one published by the pipeline.
