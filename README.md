# NoaAtlas

> A modular issue tracker & project management workspace designed for **human + AI agent collaboration** — zero concept bloat, keyboard-first, and contract-driven.

[License: MIT](./LICENSE) · [Architecture Docs](./docs/architecture/README.md) · [CLI Guide](./cli/README.md) · [OpenAPI Spec](./docs/api/openapi.json)

---

## Highlights

- **Zero-Concept-Bloat Collaboration**: Humans capture raw thoughts quickly in a personal scratchpad or any project using plain tags/labels and `#` issue autocomplete; AI agents read real repository context via `atlas` CLI (`atlas context`, `atlas bind`, `atlas search`, `atlas graph -o brief`) and structured `AgentInstructions` inheritance.
- **Multi-View Orthogonal Projections**: Switch seamlessly between **List** (multi-select & bulk actions), **Board**, **Swimlane**, **Backlog**, **Sprint**, and **StarMap** (DAG dependency graph with cycle detection & constellation clustering).
- **JQL Query Engine**: Three-stage JQL compiler supporting structured filtering (`project`, `state`, `category`, `label`, `priority`, `assignee`, `linkedIssues(...)`, temporal expressions) shared by WebUI and `atlas query`.
- **Rich Live Markdown & Mobile PWA**: Tiptap-based live Markdown editor, `#` task reference autocomplete, native `<dialog>` image lightbox & gallery, client-side image compression, and PWA `share_target` for direct mobile photo-to-issue capture.
- **OpenAPI-Driven Go CLI (`atlas`)**: `kubectl`-style commands (`get`, `patch`, `create`, `query`, `search`, `graph`, `attachments`, `context`), browser PKCE / `--headless` / PAT auth, dynamic shell completions, Kitty inline images, and Bubbletea TUI.
- **Nix Flake Ready**: Reproducible `atlas` CLI packaging via [flake.nix](./flake.nix) (`packages.atlas`, `overlays.default`).

---

## Tech Stack

| Layer | Stack |
| :--- | :--- |
| **Backend** | .NET 10, Orchard Core (`OrchardCore.Application.Mvc.Targets` — pure `ocmvc` multi-tenancy without CMS/YesSql), EF Core, PostgreSQL 18 (`ltree` + `JSONB`) |
| **Frontend** | Nuxt 4, `@nuxt/ui` v4, Tailwind CSS, Tiptap, IndexedDB offline cache + SWR + outbox sync |
| **CLI** | Go, Cobra, Bubbletea, `oapi-codegen` (generated from [docs/api/openapi.json](./docs/api/openapi.json)) |

---

## Quick Start (Local Development)

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Bun](https://bun.sh/) (for `frontend/`)
- [Go](https://go.dev/) (for `cli/`, or use Nix Flake)
- PostgreSQL 18+ (with `ltree` extension available)
- Optional: [`just`](https://github.com/casey/just) for unified checks and OpenAPI contract sync

### 1. Start PostgreSQL & Configure Backend

Copy or create `src/Noa.Atlas.Web/appsettings.Development.json` (git-ignored) with your local PostgreSQL connection string:

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Port=5432;Database=noa_atlas;Username=postgres;Password=postgres"
  }
}
```

Run the backend API:

```bash
dotnet run --project src/Noa.Atlas.Web/Noa.Atlas.Web.csproj
```

On first launch, complete the OOBE (Out-of-Box Experience) setup wizard in the WebUI to initialize the first administrator account.

### 2. Start Frontend (`frontend/`)

```bash
cd frontend
cp .env.example .env
bun install
bun run dev
```

See [frontend/.env.example](./frontend/.env.example) for `NUXT_PUBLIC_API_BASE_URL`, `NOA_API_TARGET`, and `NUXT_DEV_ALLOWED_HOSTS`.

### 3. Build or Run `atlas` CLI (`cli/`)

```bash
# With Go
cd cli && go build -o atlas ./cmd/atlas

# Or with Nix Flake
nix run .#atlas -- --help
```

Log in to your instance:

```bash
atlas auth login --api-url http://localhost:5000 --frontend-url http://localhost:3000
```

See [cli/README.md](./cli/README.md) for `--headless`, `--no-browser`, PAT (`ATLAS_TOKEN`), multi-profile, and AI-agent usage.

---

## Installing `atlas` CLI via Nix Flake / Home Manager

Add this repository as a flake input:

```nix
{
  inputs = {
    nixpkgs.url = "github:nixos/nixpkgs/nixos-unstable";
    noa-atlas.url = "github:chisaato/NoaAtlas";
    # Optional: reuse your nixpkgs
    # noa-atlas.inputs.nixpkgs.follows = "nixpkgs";
  };
}
```

Then either install the package directly or apply `noa-atlas.overlays.default`:

```nix
# Direct package reference in Home Manager
home.packages = [
  inputs.noa-atlas.packages.${pkgs.system}.atlas
];

# Or via overlay
nixpkgs.overlays = [ inputs.noa-atlas.overlays.default ];
# then use pkgs.atlas
```

---

## Production Deployment

NoaAtlas is designed for **decoupled frontend/backend deployment** (separate origins + CORS) using [Dockerfile](./Dockerfile) (API) and [frontend/Dockerfile](./frontend/Dockerfile) (Web).

### Backend (`Dockerfile`) Environment Variables

| Variable | Required | Description |
| :--- | :--- | :--- |
| `ConnectionStrings__Default` | Yes | PostgreSQL connection string (`Host=...;Port=5432;Database=...;Username=...;Password=...`) |
| `DataProtection__Key` | Yes (multi-pod / stateless) | Base64-encoded 32-byte key (`openssl rand -base64 32`) for stateless ASP.NET DataProtection key ring; supports `DataProtection__PreviousKeys__0` for rotation |
| `Auth__Jwt__SigningKey` | Yes | High-entropy secret for JWT access token signing |
| `Auth__PublicApiBaseUrl` | Recommended | Public HTTPS URL of the API (e.g. `https://api.example.com`) |
| `Auth__FrontendBaseUrl` | Yes | Public HTTPS URL of the WebUI (e.g. `https://app.example.com`) |
| `Auth__Cors__AllowedOrigins__0` | Yes | Allowed frontend origin(s) for CORS |
| `Storage__Provider` | Optional | `Local` (default, uses `App_Data/attachments`) or `S3` (`Storage__S3__Endpoint`, `Bucket`, `AccessKeyId`, `SecretAccessKey`) |
| `Auth__Oidc__Providers__0__*` | Optional | Upstream OIDC provider configuration (Issuer, ClientId, ClientSecret, etc.) |

### Frontend (`frontend/Dockerfile`) Environment Variables

| Variable | Required | Description |
| :--- | :--- | :--- |
| `NUXT_PUBLIC_API_BASE_URL` | Yes | Public HTTPS URL of the API (e.g. `https://api.example.com`) |

---

## Development & Verification

Run all repository checks (guardrails, backend integration tests, EF Core migration drift check, Go CLI race tests, frontend OpenAPI check, unit tests, and Nuxt typecheck):

```bash
just check
```

When modifying backend API controllers or DTOs, regenerate the OpenAPI snapshot and downstream clients:

```bash
just sync-contract
```

---

## Repository Layout

- `src/Noa.Atlas.Abstractions/` — Shared module contracts
- `src/Noa.Atlas.Modules.Issues/` — Core domain, EF Core + PG18 mappings, JQL, StarMap, Auth/OIDC, Attachments
- `src/Noa.Atlas.Web/` — ASP.NET Core / Orchard Core `ocmvc` host
- `frontend/` — Nuxt 4 + `@nuxt/ui` v4 WebUI & PWA
- `cli/` — Go `atlas` CLI & Bubbletea TUI
- `docs/architecture/` — Product principles, domain model, JQL/views, and AI/plugin roadmap
- `docs/adr/` — Architecture Decision Records
- `tests/` — Backend integration & OpenAPI contract tests

---

## License

[MIT](./LICENSE)
