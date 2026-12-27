# Running your own sync server

The server keeps only encrypted data, in SQLite, and never has the key to it. An app says whose data it is with a sync code: a long random key made up on the first device. No account is needed.

From the repository root:

```bash
docker build -f server/Elio.SyncServer/Dockerfile -t shellhouse-sync .
docker run -d -p 8080:8080 -v shellhouse-sync:/data shellhouse-sync
```

The container listens on plain HTTP on port 8080, so put a reverse proxy with HTTPS in front of it. Then choose **My own sync server** in the Sync window and enter its address.

**Behind a proxy**, set `Sync__BehindProxy=true` so that request limits count each visitor rather than the proxy; without it everyone shares one allowance, and the server says so in its log when it sees the proxy's header. Also set `Sync__TrustedProxies` to the proxy's address or network, for example `172.17.0.1` or `172.16.0.0/12`, several separated by commas. Then `X-Forwarded-For` is believed only from there. Left empty, it is believed from anyone, so a caller who can reach the container directly can claim any address and get around every limit: in that case make sure nothing reaches the container except through the proxy.

**Disk.** A sync code costs nothing to make up, so the server keeps at most `Sync__MaxVaults` stores of data and refuses to start new ones beyond that. Set `Sync__VaultIdleDays` to have stores that no device has read or written for that many days removed; a device that returns later starts sync again from its own copy.

**Shared terminals.** The same server also passes shared terminals along (turn it off with `Sync__ShareRelay=false`). It only ever sees bytes already encrypted between the two ends. This uses WebSockets on `/v1/share/host` and `/v1/share/join/{id}`, so the reverse proxy must forward the upgrade: for nginx, `proxy_http_version 1.1;`, `proxy_set_header Upgrade $http_upgrade;`, `proxy_set_header Connection "upgrade";`, and turn buffering off for those paths. Caddy and Traefik do this on their own. Set the proxy's read timeout above 30 seconds (for example `proxy_read_timeout 120s;`): the server and the apps send a keep-alive every 30 seconds, so a quiet terminal stays connected as long as the timeout is longer than that. The address of a viewer's request ends in the room id; the server keeps it out of its own log, and you may want to keep it out of the proxy's access log too.

| Setting | Meaning |
| --- | --- |
| `Sync__StaticTokens` | Fixed tokens instead of sync codes: `token=account` pairs separated by semicolons |
| `Sync__Database` | The SQLite file. `/data/sync.db` in the container |
| `Sync__MaxBytes` | How much one account may store. The encrypted library and keyring arrive as base64 text, so together they may be up to twice this many characters. Defaults to 4 MB |
| `Sync__MaxVaults` | How many stores of data the server keeps, for everyone together. Defaults to 100000 |
| `Sync__VaultIdleDays` | Stores not read or written for this many days are removed. Defaults to 0, which keeps them for ever |
| `Sync__BehindProxy` | `true` when a reverse proxy is in front and passes `X-Forwarded-For` |
| `Sync__TrustedProxies` | The proxy's addresses or networks, separated by commas. Only these are believed about who a request came from. Empty believes anyone |
| `Sync__AccountsWithoutSignIn` | `false` takes only static tokens, no sync codes |
| `Sync__NewAccountsPerDay` | How many new stores one address may start in a day with sync codes. Defaults to 10 |
| `Sync__ShareRelay` | `false` turns off passing shared terminals along |
| `Sync__ShareWithoutAccount` | `false` lets only holders of a static token or a sync code share terminals through the server |
| `Sync__ShareRoomsPerAccount` | How many terminals one account may share at a time. Defaults to 4 |
| `Sync__ShareViewersPerRoom` | How many people may watch one shared terminal at a time. Defaults to 16 |
