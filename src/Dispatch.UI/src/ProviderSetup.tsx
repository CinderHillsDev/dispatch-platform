import { type CSSProperties } from "react";
import script from "./setup/connect-microsoft-365.ps1?raw";

const SCRIPT_NAME = "connect-microsoft-365.ps1";

// Setup steps for sending through the organization's own mail service. The script ships inside the dashboard so
// it always matches this version and works on a server with no internet browsing.
export function ProviderSetup({ provider }: { provider: string }) {
  if (provider === "MicrosoftGraph") return (
    <div className="panel" style={box}>
      <strong>Set up Microsoft 365</strong>
      <InternalOnly />
      <p style={para}>
        Dispatch signs in to your own tenant over HTTPS, so there is no relay to pay for and port 25 isn't used.
        A Microsoft 365 admin runs this once. It creates an app that can only send as the mailboxes you name.
      </p>
      <ol style={steps}>
        <li><button type="button" onClick={download}>Download the setup script</button></li>
        <li>
          In PowerShell, from the folder you saved it to, run:
          <code style={command}>powershell -ExecutionPolicy Bypass -File .\{SCRIPT_NAME} -Mailbox alerts@example.com</code>
          List more mailboxes with commas. Add <code>-AllowLargeMessages</code> for messages over about 3 MB, such as
          scans; this also lets the app read those mailboxes.
        </li>
        <li>Sign in when asked, then copy the three values it prints into the boxes below.</li>
      </ol>
      <p style={para}>New access can take up to 2 hours to start working. The secret lasts 12 months; run the script with <code>-RenewSecret</code> before then.</p>
    </div>
  );

  if (provider === "GoogleWorkspaceRelay") return (
    <div className="panel" style={box}>
      <strong>Set up Google Workspace</strong>
      <InternalOnly />
      <p style={para}>Google's own relay is part of Workspace and uses port 587. An admin turns it on once.</p>
      <ol style={steps}>
        <li>In the Google Admin console, open Apps, Google Workspace, Gmail, Routing, and add an <strong>SMTP relay service</strong> setting.</li>
        <li>Allowed senders: <strong>Only addresses in my domains</strong>.</li>
        <li>
          Authentication: <strong>Only accept mail from the specified IP addresses</strong>, and add this server's public
          IP address. If that address changes or is shared, choose <strong>Require SMTP Authentication</strong> instead and
          enter a username and app password below.
        </li>
        <li>Turn on <strong>Require TLS encryption</strong>, then save. Google says it can take up to 24 hours to start working.</li>
      </ol>
    </div>
  );

  return null;
}

function download() {
  const url = URL.createObjectURL(new Blob([script], { type: "text/plain" }));
  const a = document.createElement("a");
  a.href = url;
  a.download = SCRIPT_NAME;
  a.click();
  URL.revokeObjectURL(url);
}

function InternalOnly() {
  return (
    <p style={para}>
      <strong>Internal mail only.</strong> Dispatch won't send to anyone outside the domains you list. A message with
      any outside recipient uses your other relays, or fails with the reason if there are none. If this isn't your
      catch-all relay, add a routing rule for each of your domains.
    </p>
  );
}

const box: CSSProperties = { fontSize: 13, margin: "10px 0" };
const para: CSSProperties = { margin: "6px 0", lineHeight: 1.5 };
const steps: CSSProperties = { margin: "6px 0", paddingLeft: 20, lineHeight: 1.6 };
const command: CSSProperties = { display: "block", margin: "6px 0", padding: 8, overflowWrap: "anywhere", userSelect: "all" };
