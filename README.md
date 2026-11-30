# VaultDemo — HashiCorp Vault in Docker with .NET

A minimal .NET 10 console app that reads secrets from a HashiCorp Vault server running in Docker, using **AppRole** authentication and the **KV v2** secrets engine (via the [VaultSharp](https://github.com/rajanadar/VaultSharp) client).

---

## 1. Prerequisites

- Docker Desktop (Windows / macOS / Linux)
- .NET 10 SDK
- The Vault CLI is optional — all the setup commands below can also be run with `docker exec`.

---

## 2. Run HashiCorp Vault in Docker

### 2a. Dev mode (quick start, data is in‑memory)

Dev mode is perfect for local testing. The server auto‑unseals and prints a root token on startup.

```powershell
docker run -d `
  --name vault `
  --cap-add=IPC_LOCK `
  -p 8200:8200 `
  -e VAULT_DEV_ROOT_TOKEN_ID=root `
  -e VAULT_DEV_LISTEN_ADDRESS=0.0.0.0:8200 `
  hashicorp/vault:latest
```

- UI: <http://127.0.0.1:8200> (login with token `root`)
- API address used by the app: `http://127.0.0.1:8200`

> Dev mode wipes all data when the container is restarted. Use the production‑style setup below if you need persistence.

### 2b. Production‑style mode with file storage (optional)

Create `docker-compose.yml`:

```yaml
services:
  vault:
    image: hashicorp/vault:latest
    container_name: vault
    cap_add: ["IPC_LOCK"]
    ports: ["8200:8200"]
    environment:
      VAULT_ADDR: http://0.0.0.0:8200
    volumes:
      - ./vault/config:/vault/config
      - ./vault/file:/vault/file
      - ./vault/logs:/vault/logs
    command: server
```

And `vault/config/vault.hcl`:

```hcl
storage "file" {
  path = "/vault/file"
}

listener "tcp" {
  address     = "0.0.0.0:8200"
  tls_disable = 1
}

ui = true
disable_mlock = true
```

Then:

```powershell
docker compose up -d
docker exec -it vault vault operator init      # save unseal keys + root token
docker exec -it vault vault operator unseal    # run 3 times with different keys
```

---

## 3. Configure Vault (enable KV v2 + AppRole)

Open a shell inside the container:

```powershell
docker exec -it vault sh
export VAULT_ADDR=http://127.0.0.1:8200
export VAULT_TOKEN=root     # or the token from `vault operator init`
```

### 3a. Enable the KV v2 engine at mount path `kv`

```sh
vault secrets enable -path=kv -version=2 kv
```

### 3b. Write the secret the app reads

The app reads path **`muktopay`** under mount **`kv`** and expects keys `admin_key` and `oper_key`:

```sh
vault kv put kv/muktopay admin_key="my-admin-value" oper_key="my-oper-value"
```

Verify:

```sh
vault kv get kv/muktopay
```

### 3c. Create a policy that can read that secret

```sh
vault policy write muktopay-read - <<EOF
path "kv/data/muktopay" {
  capabilities = ["read"]
}
EOF
```

> Note the `kv/data/muktopay` path — KV v2 requires the extra `/data/` segment in policies even though the CLI/SDK hide it.

### 3d. Enable AppRole and create a role

```sh
vault auth enable approle

vault write auth/approle/role/muktopay-app \
    token_policies="muktopay-read" \
    token_ttl=1h \
    token_max_ttl=4h
```

### 3e. Fetch the `role_id` and a `secret_id`

```sh
vault read auth/approle/role/muktopay-app/role-id
vault write -f auth/approle/role/muktopay-app/secret-id
```

Copy the two returned values — they are what the .NET app authenticates with.

---

## 4. The .NET app (`Program.cs`)

Package reference (already in `VaultDemo.csproj`):

```xml
<PackageReference Include="VaultSharp" Version="1.17.5.1" />
```

Core of the program:

```csharp
using VaultSharp;
using VaultSharp.V1.AuthMethods;
using VaultSharp.V1.AuthMethods.AppRole;

var vaultAddr = Environment.GetEnvironmentVariable("VAULT_ADDR") ?? "http://127.0.0.1:8200";
var roleId    = Environment.GetEnvironmentVariable("VAULT_ROLE_ID")
                ?? throw new InvalidOperationException("VAULT_ROLE_ID is not set");
var secretId  = Environment.GetEnvironmentVariable("VAULT_SECRET_ID")
                ?? throw new InvalidOperationException("VAULT_SECRET_ID is not set");

IAuthMethodInfo auth = new AppRoleAuthMethodInfo(roleId, secretId);
IVaultClient   vault = new VaultClient(new VaultClientSettings(vaultAddr, auth));

var secret = await vault.V1.Secrets.KeyValue.V2.ReadSecretAsync(
    path: "muktopay",
    mountPoint: "kv");

Console.WriteLine($"admin_key = {secret.Data.Data["admin_key"]}");
Console.WriteLine($"oper_key  = {secret.Data.Data["oper_key"]}");
```

### What each piece maps to

| Code element                       | Vault concept                                         |
| ---------------------------------- | ----------------------------------------------------- |
| `VAULT_ADDR`                       | HTTP address of the Vault server (`http://127.0.0.1:8200`) |
| `AppRoleAuthMethodInfo(role, sec)` | Logs in using the AppRole auth method                 |
| `mountPoint: "kv"`                 | The mount path where KV v2 was enabled                |
| `path: "muktopay"`                 | The secret's path inside that mount                   |
| `secret.Data.Data["admin_key"]`    | A field stored at that path                           |

> The current `Program.cs` hard‑codes the `role_id` / `secret_id` for convenience — swap them for the `Environment.GetEnvironmentVariable(...)` lines shown above before committing or deploying.

---

## 5. Run the app

```powershell
# from the project directory
$env:VAULT_ADDR      = "http://127.0.0.1:8200"
$env:VAULT_ROLE_ID   = "<role-id from step 3e>"
$env:VAULT_SECRET_ID = "<secret-id from step 3e>"

dotnet run
```

Expected output:

```
admin_key = my-admin-value
oper_key  = my-oper-value
```

---

## 6. Troubleshooting

| Symptom                                                   | Likely cause                                                           |
| --------------------------------------------------------- | ---------------------------------------------------------------------- |
| `connection refused` on `127.0.0.1:8200`                  | Container isn't running or port not published. Check `docker ps`.      |
| `permission denied` reading the secret                    | The AppRole's policy is missing `path "kv/data/muktopay"` read access. |
| `invalid secret id` / `failed to validate credentials`    | Secret ID expired or was consumed. Generate a new one (step 3e).       |
| `no handler for route 'kv/data/muktopay'`                 | KV v2 not enabled at mount `kv`, or wrong mount path in the code.      |
| App works right after `docker run` but fails after reboot | You're on dev mode — switch to the file‑storage compose setup.         |

---

## 7. Useful commands

```powershell
# Status
docker exec -it vault vault status

# List enabled secrets engines / auth methods
docker exec -it vault vault secrets list
docker exec -it vault vault auth list

# Re-issue a secret_id
docker exec -it vault vault write -f auth/approle/role/muktopay-app/secret-id

# Update a key in the secret
docker exec -it vault vault kv put kv/muktopay admin_key="new" oper_key="new"
```
