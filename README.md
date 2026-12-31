<div align="center">

# Dispatch SMTP Relay

**Self-hosted .NET email relay - forward mail from your apps to any cloud provider**

[![Build](https://github.com/CinderHillsDev/dispatch-platform/actions/workflows/build.yml/badge.svg)](https://github.com/CinderHillsDev/dispatch-platform/actions)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20Docker-lightgrey)](https://docs.dispatchrelay.app/deployment/overview/)

Point your applications and devices at Dispatch over **SMTP** (the standard ports **25** and **587** by default - it falls back to **2525** only if 25 is already taken) or a Mailgun-compatible **HTTP API**. Dispatch queues every message durably and forwards it to a dozen providers - Mailgun, SendGrid, Amazon SES, Postmark, Resend, SparkPost, SMTP2GO, Maileroo, Emailit, Bird, Azure Communication Services - or any SMTP smart host, with a live web dashboard to monitor, configure, and troubleshoot everything.

### 📚 **[Read the documentation →](https://docs.dispatchrelay.app/)**

![Dispatch Dashboard Screenshot](docs/images/dashboard.png)

</div>

---

## Why Dispatch?

Most applications need to send email. Wiring every app directly to a cloud provider means scattered credentials, no central log, and no fallback when a provider has an outage. Dispatch sits in the middle:

```
Your apps / devices  →  Dispatch SMTP (port 25/587)   ─┐
                                                         ├→  Mailgun / SendGrid / Azure / SMTP …
Your apps / scripts  →  Dispatch API  (port 8025)      ─┘
         ↑                       ↕
    202 / 250 OK instantly   spool directory
    (before any DB or        (durable in-flight queue)
     network call)                  ↕
                              relay_log in the database
                              (after-the-fact history)
                                    ↕
                             Web UI (port 8420)
                         Configure · Monitor · Debug
```

- **`250 OK` before anything else** - Dispatch writes the message to a local spool file and acknowledges the sender immediately. The database is written to only *after* the provider accepts the message.
- **The spool directory is the queue** - `.eml` files survive restarts, crashes, and database outages. If the database is down, mail still flows.
- **One place for credentials** - rotate an API key once, not in every app.
- **Test before you commit** - verify provider credentials with a live relay log, or capture mail to the **Local Inbox** without delivering anything.

## Features

- **Two ways in** - SMTP (STARTTLS, optional AUTH) and a Mailgun-compatible HTTP/HTTPS API with per-key tokens.
- **Your own mail service** - send internal mail through your Microsoft 365 tenant (Graph API) or Google Workspace's SMTP relay, with guided setup and no paid relay or port 25.
- **Fifteen providers** - Microsoft 365, Google Workspace, Mailgun, SendGrid, Amazon SES, Postmark, Resend, SparkPost, SMTP2GO, Maileroo, Emailit, Telnyx, Bird, Azure Communication Services, generic SMTP - plus **Local** capture mode. CC/BCC, attachments, and custom headers everywhere.
- **[Local Inbox](https://docs.dispatchrelay.app/sending/local-inbox/)** - a built-in mail trap: capture and inspect what your app sends, without delivering anything. Great for development and CI.
- **Durable spool** - instant `250 OK`, auto-retry with back-off, retry-from-UI for failures.
- **Smart routing** - send by sender/recipient domain to different relays, with a catch-all default and a simulate tool.
- **Live dashboard** - real-time counters, a searchable message log with sandboxed HTML preview, reports, and one-click provider testing.
- **Secure by default** - HTTPS-only dashboard, a shared TLS cert for SMTP + the API, bcrypt-hashed passwords & API keys, encrypted secrets at rest, CIDR allow-lists so it's never an open relay.
- **Privacy first - no call home** - no telemetry, no analytics, no usage stats, no automatic update pings. The only outbound connections are to the mail providers you configure; updates are applied from a signed package you upload yourself.
- **Observability** - unauthenticated `/health` and Prometheus `/metrics` (dashboard-port, allow-list-gated).
- **Deploy anywhere** - Windows & Linux installers, a multi-arch Docker image, or a ready-to-import virtual appliance for Hyper-V, VMware, KVM & Proxmox. No database server to install: Dispatch bundles SQLite, or points at a PostgreSQL, MariaDB/MySQL or SQL Server you already run ([docs/database.md](docs/database.md)).

### Platform support

| Platform | Status |
|---|---|
| Windows (Service + MSI) | Supported |
| Linux (systemd, glibc; x64 + arm64) | Supported |
| Docker / containers (amd64 + arm64) | Supported |
| macOS | **No released installer.** The runtime works and it has been run there, but #48's packaging was withdrawn: on a real Mac Gatekeeper kills the daemon at exec over a download-provenance attribute that no CI runner can reproduce. macOS packaging is not being worked on |
| FreeBSD, musl Alpine | Not supported |

## Quickstart

The fastest way to try Dispatch is Docker Compose - it brings up Dispatch **and** its database together:

```bash
git clone https://github.com/CinderHillsDev/dispatch-platform.git
cd dispatch-platform
docker compose up -d --build
# dashboard → https://localhost:8420  (self-signed cert; default login password in docker-compose.yml)
```

Then open **https://localhost:8420**, set the admin password, add a relay, and point your apps at `localhost:25` (SMTP) or `localhost:8025` (HTTP API).

> **Tip:** Dispatch listens on the standard SMTP ports **25** and **587**. Install it on a host with **no other SMTP software** (Postfix, Sendmail, Exim, …) so those ports are free - otherwise Dispatch falls back to **2525**.

➡️ Full guide: **[Quickstart](https://docs.dispatchrelay.app/start/quickstart/)** · **[How it works](https://docs.dispatchrelay.app/start/how-it-works/)**

### One-click cloud deploy

[![Deploy to Azure](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2FCinderHillsDev%2Fdispatch-platform%2Fmain%2Fdeploy%2Fazure%2Fazuredeploy.json)

Spins up an Ubuntu VM and installs Dispatch via cloud-init - no Marketplace account needed. See **[deploy/azure/](deploy/azure/)**.

## Documentation

Everything lives on the docs site: **https://docs.dispatchrelay.app/** · release history is in the
**[changelog](CHANGELOG.md)**.

| | |
|---|---|
| **[Deployment](https://docs.dispatchrelay.app/deployment/overview/)** | Docker, Linux, Windows, and the virtual appliance |
| **[Relay providers](https://docs.dispatchrelay.app/providers/overview/)** | Per-provider setup and settings |
| **[Sending mail](https://docs.dispatchrelay.app/sending/smtp/)** | SMTP, HTTP API, Local Inbox, message features |
| **[Routing](https://docs.dispatchrelay.app/routing/)** | Route by sender/recipient domain |
| **[Configuration](https://docs.dispatchrelay.app/configuration/overview/)** | Settings model + full config-key reference |
| **[Security](https://docs.dispatchrelay.app/security/)** | Auth, access control, encryption, TLS |
| **[API reference](https://docs.dispatchrelay.app/reference/api/)** | The HTTP ingestion API |

## Security

Safe by default: the dashboard is HTTPS-only, secrets are encrypted at rest (AES-256-GCM with a portable, access-restricted key file on every platform - so a database backup can be restored on another machine by also restoring the key file), passwords and API keys are bcrypt-hashed, and SMTP + the API are closed to anything outside private ranges so a fresh install is never an open relay.

**Privacy first - no call home.** Dispatch never phones home: no telemetry, no analytics, no usage stats, and no automatic update polling. The only outbound connections it makes are to the mail providers you configure; updates are applied only from a signed package you upload yourself. Nothing about your install or your mail is sent to us or any third party.

Full details: **[Security docs](https://docs.dispatchrelay.app/security/)**. Please report vulnerabilities privately by email to **security@dispatchrelay.app** rather than in public.

## Building from source

Prerequisites: the **.NET 10 SDK** and **Node.js 20+**. Docker is optional - only needed to test against a database server rather than the bundled SQLite default.

```bash
git clone https://github.com/CinderHillsDev/dispatch-platform.git
cd dispatch-platform
docker compose up -d                       # bundled SQLite; schema auto-created on first run
cd src/Dispatch.UI && npm install && npm run build && cd ../..
rm -rf src/Dispatch.Web/wwwroot && mkdir -p src/Dispatch.Web/wwwroot
cp -r src/Dispatch.UI/dist/* src/Dispatch.Web/wwwroot/
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/Dispatch.Service
```

`appsettings.Development.json` (git-ignored) needs at least a connection string and an `AdminPassword`. Tests: `dotnet test` - the Data integration tests run against bundled SQLite by default, or set `DISPATCH_TEST_ENGINE` + `DISPATCH_TEST_SQL` to run them against another engine. The documentation site lives in its own repo (`dispatch-docs`, published at [docs.dispatchrelay.app](https://docs.dispatchrelay.app/)); the marketing site is `dispatch-website`.

## Adding a provider

Implement `IRelayProvider` in `Dispatch.Providers` (see `SendGridProvider.cs`), wire it into `RelayProviderFactory`, then add the UI fields and tests.

## Contributing

Contributions are welcome - bug reports, features, providers, docs, and tests. See **[CONTRIBUTING.md](CONTRIBUTING.md)** for the dev setup, how to run the tests, and the PR flow. Please report security issues privately per **[SECURITY.md](SECURITY.md)**.

## Licence

Dispatch is free and open source software, released under the **[Apache License 2.0](LICENSE)**. © 2026 CinderHills. You are free to use, modify, and redistribute it, including commercially; no license key is required to run it.
