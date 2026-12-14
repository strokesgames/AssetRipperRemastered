# Security Policy

## Reporting a vulnerability

Please report security problems privately by email to **rtxgorillagames@gmail.com**, not in a public issue. Include:

- the AssetRipperRemastered version (shown at the bottom of every page and in the log);
- your operating system;
- what an attacker can do, and the steps or a minimal example that shows it;
- whether official [AssetRipper](https://github.com/AssetRipper/AssetRipper) is affected too, if you know.

Do not send game files. Please give time for a fix to be released before making the problem public.

If the problem is in code that comes unchanged from upstream AssetRipper, official AssetRipper is affected too. Upstream fixes are merged here regularly.

## Supported versions

Only the latest release gets security fixes. Older releases and builds from source of older commits are not updated; please update to the latest release from the [Releases](https://github.com/strokesgames/AssetRipperRemastered/releases) page.

## Scope

AssetRipperRemastered is a desktop program that reads game files on your computer. Its attack surface is small, and these are the parts that matter:

- **The local web server.** The interface is a web server that listens on `127.0.0.1` only, so other computers cannot reach it. It accepts only the host names `localhost` and `127.0.0.1`, and it rejects requests with a foreign `Origin` header or a `Sec-Fetch-Site` header of `cross-site` or `same-site` with HTTP 403, so web pages open in your browser cannot send it commands. Any program running on the same computer can still use it, like any local program.
- **The MCP server tools.** They are off unless the program is started with `--mcp-tools`. When they are on, local programs can use them to read and write any file the program can access, without authentication, so turn them on only on a computer where you trust every local program.
- **The update check.** At startup the program sends one HTTPS request to `api.github.com` to look for a newer release. It sends no token, cookie, file or setting; its User-Agent holds only the product name and version; redirects are not followed. Apart from it, the program sends no requests over the internet. It can be turned off in Settings or with `--no-update-check`.
- **Reading game files.** Games and their files are untrusted input. A crash or hang on a malformed file is a bug worth reporting; running code from a game file, or reading or writing files that a load or export should not touch, is a security problem.

Out of scope: what exported projects or recovered scripts do when you open them in Unity (they contain the game's own code and data), and problems that need an attacker who can already run programs as your user.
