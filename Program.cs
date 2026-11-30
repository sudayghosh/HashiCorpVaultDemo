using VaultSharp;
using VaultSharp.V1.AuthMethods;
using VaultSharp.V1.AuthMethods.AppRole;

var vaultAddr = Environment.GetEnvironmentVariable("VAULT_ADDR") ?? "http://127.0.0.1:8200";
var roleId = "8bcc6d9c-79d1-21d2-64f5-a3e678410ac7";
    
    //Environment.GetEnvironmentVariable("VAULT_ROLE_ID")
    //            ?? throw new InvalidOperationException("VAULT_ROLE_ID is not set");
var secretId = "34ef862b-2264-60b1-a43d-1661a61d4db2";

IAuthMethodInfo auth = new AppRoleAuthMethodInfo(roleId, secretId);
IVaultClient vault = new VaultClient(new VaultClientSettings(vaultAddr, auth));

var secret = await vault.V1.Secrets.KeyValue.V2.ReadSecretAsync(
    path: "muktopay",
    mountPoint: "kv");

Console.WriteLine($"admin_key = {secret.Data.Data["admin_key"]}");
Console.WriteLine($"oper_key     = {secret.Data.Data["oper_key"]}");