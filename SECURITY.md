# Security Policy

## Supported Versions

Only the latest released version of Wired for Windows receives security fixes.

## Reporting a Vulnerability

**Do not open a public GitHub issue for security vulnerabilities.**

Please use GitHub Private Vulnerability Reporting: the **Security** tab of this repository, then
[**Report a vulnerability**](https://github.com/nark/Wired-Windows/security/advisories/new). A flaw in the protocol or its cryptography concerns every Wired program: report it to
[WiredSwift](https://github.com/nark/WiredSwift/security/advisories/new).

### What to include

- A clear description of the issue
- Steps to reproduce
- Affected versions, and the version of Windows
- Estimated impact
- Any proof of concept, log or screenshot that helps

### What to expect

| Step | Timeline |
|------|----------|
| Acknowledgement | Within 72 hours |
| Triage and severity assessment | Within 7 days |
| Patch and coordinated disclosure | Within 90 days |

If you would like to remain uncredited in release notes or advisories, say so in the report.

## Attack Surface

- **What a server sends**: every text, list, picture and file is treated as hostile
- **The boundary between Swift and C#** (`Bridge/`, `App/src/Wired.Bridge`)
- **Identity of servers**, and what happens when it changes
- **Offline messages** and the private keys that open them
- **Passwords and history**, sealed for the Windows account (DPAPI)
- **`wired://` links**, from a message, a web page or another program
- **Names of files** received from servers, and where downloads are written
- **Pictures behind web addresses**, which are only asked for when the user says so
- **Packages**: how they are built, and the libraries they hold

## Out of Scope

- Issues in third-party dependencies that should be reported upstream first
- Attacks that need administrator rights, or a program that already runs in the same Windows account
- Unsupported or outdated releases
- Purely theoretical concerns without a credible exploitation path

## For Users

What Wired protects, and what it does not, is explained at https://wired.read-write.fr/security/
