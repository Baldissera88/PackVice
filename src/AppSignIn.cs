namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;

    // Unattended sign-in as an app registration (client credentials) with a certificate or a client secret.
    public sealed class AppSignInInfo
    {
        public const string Certificate = "certificate", Secret = "secret";

        public string Tenant, ClientId, Method, Thumbprint, ClientSecret;

        // What is missing or wrong, in one sentence, or null.
        public string Problem()
        {
            if (SignInConfig.NormalizeTenant(Tenant) == "organizations") return "Enter the tenant ID or the tenant domain.";
            if (!Guids.IsGuid(ClientId)) return "Enter the client ID of the app registration.";
            if (Method == Certificate) return CleanThumbprint(Thumbprint).Length == 40 ? null : "Enter the thumbprint of the certificate (40 characters).";
            if (Method == Secret) return string.IsNullOrEmpty(ClientSecret) ? "Enter the client secret." : null;
            return "Choose a certificate or a client secret.";
        }

        // A thumbprint as it is copied from the certificate window can carry spaces and an invisible first character.
        public static string CleanThumbprint(string t)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in t ?? "")
                if (Uri.IsHexDigit(c)) b.Append(char.ToUpperInvariant(c));
            return b.ToString();
        }
    }

    // The saved app sign-in: one file, all of it encrypted with DPAPI for the current user.
    public sealed class AppSignInStore
    {
        readonly string file;
        readonly ISecretProtector protector;

        public AppSignInStore(string folder, ISecretProtector protector)
        {
            file = Path.Combine(folder, "app-signin.bin");
            this.protector = protector;
        }

        public static AppSignInStore Default()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return new AppSignInStore(Path.Combine(Path.Combine(local, "PackVice"), "Automation"), new DpapiProtector());
        }

        public string FilePath { get { return file; } }
        public bool Exists { get { return File.Exists(file); } }

        public void Save(AppSignInInfo i)
        {
            string problem = i.Problem();
            if (problem != null) throw new ArgumentException(problem);
            string value = i.Method == AppSignInInfo.Secret ? i.ClientSecret : AppSignInInfo.CleanThumbprint(i.Thumbprint);
            string text = "v1\n" + i.Method + "\n" + SignInConfig.NormalizeTenant(i.Tenant) + "\n" + Guids.Clean(i.ClientId) + "\n" + value;
            SafeIo.WriteAtomic(file, protector.Protect(Encoding.UTF8.GetBytes(text)));
            Settings.Set(PrefKeys.AppSignInTenant, SignInConfig.NormalizeTenant(i.Tenant));
            Settings.Set(PrefKeys.AppSignInClientId, Guids.Clean(i.ClientId));
            Settings.Set(PrefKeys.AppSignInMethod, i.Method);
        }

        // null when nothing is saved. Throws GraphException when the file cannot be used.
        public AppSignInInfo Load()
        {
            if (!File.Exists(file)) return null;
            string[] l;
            try { l = Encoding.UTF8.GetString(protector.Unprotect(SafeIo.ReadLimited(file, SafeIo.MaxSmallFile))).Split(new char[] { '\n' }, 5); }
            catch (Exception) { l = null; }
            if (l == null || l.Length < 5 || l[0] != "v1")
                throw new GraphException("The saved app sign-in cannot be read by this Windows user. Set it up again.");
            AppSignInInfo i = new AppSignInInfo();
            i.Method = l[1];
            i.Tenant = l[2];
            i.ClientId = l[3];
            if (i.Method == AppSignInInfo.Secret) i.ClientSecret = l[4];
            else i.Thumbprint = l[4];
            return i;
        }

        public void Clear()
        {
            if (File.Exists(file)) File.Delete(file);
            Settings.Remove(PrefKeys.AppSignInTenant);
            Settings.Remove(PrefKeys.AppSignInClientId);
            Settings.Remove(PrefKeys.AppSignInMethod);
        }
    }

    // The signed JSON Web Token that proves the app has the private key of its certificate (RS256).
    public static class ClientAssertion
    {
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
        const string CngText = "PackVice cannot use the private key of this certificate. It is probably kept by a Key Storage Provider (CNG). Use a certificate made with the provider \"Microsoft Enhanced RSA and AES Cryptographic Provider\".";

        public static string Base64Url(byte[] b)
        {
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public static string Create(X509Certificate2 cert, string clientId, string audience, DateTime nowUtc, string id)
        {
            if (cert == null) throw new ArgumentNullException("cert");
            long now = (long)(nowUtc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

            JsonWriter h = new JsonWriter(true);
            h.Begin(null);
            h.Str("alg", "RS256");
            h.Str("typ", "JWT");
            h.Str("x5t", Base64Url(cert.GetCertHash()));
            h.End();

            JsonWriter c = new JsonWriter(true);
            c.Begin(null);
            c.Str("aud", audience);
            c.Str("iss", clientId);
            c.Str("sub", clientId);
            c.Str("jti", id);
            c.Num("nbf", now);
            c.Num("iat", now);
            c.Num("exp", now + (long)Lifetime.TotalSeconds);
            c.End();

            string signed = Base64Url(Encoding.UTF8.GetBytes(h.ToString())) + "." + Base64Url(Encoding.UTF8.GetBytes(c.ToString()));
            return signed + "." + Base64Url(Sign(cert, Encoding.ASCII.GetBytes(signed)));
        }

        // Tests replace it: a certificate made in code cannot be given its key on every runtime.
        internal static Func<X509Certificate2, RSA> PrivateKey = KeyOf;

        static RSA KeyOf(X509Certificate2 cert)
        {
            if (!cert.HasPrivateKey) throw new GraphException("The certificate has no private key on this PC. Import it with its private key (.pfx).");
            RSA key;
            try { key = cert.PrivateKey as RSA; }
            catch (Exception) { throw new GraphException(CngText); }
            if (key == null) throw new GraphException(CngText);
            return key;
        }

        static byte[] Sign(X509Certificate2 cert, byte[] data)
        {
            RSA key = PrivateKey(cert);
            byte[] hash;
            using (SHA256 sha = SHA256.Create()) hash = sha.ComputeHash(data);
            string oid = CryptoConfig.MapNameToOID("SHA256");
            RSACryptoServiceProvider csp = key as RSACryptoServiceProvider;
            try
            {
                if (csp != null) return csp.SignHash(hash, oid);
                RSAPKCS1SignatureFormatter f = new RSAPKCS1SignatureFormatter(key);
                f.SetHashAlgorithm("SHA256");
                return f.CreateSignature(hash);
            }
            catch (CryptographicException)
            {
                if (csp == null) throw new GraphException(CngText);
                // A key opened with the old RSA provider cannot sign SHA256. The AES provider opens the same key and can.
                try
                {
                    CspKeyContainerInfo info = csp.CspKeyContainerInfo;
                    CspParameters p = new CspParameters(24);
                    p.KeyContainerName = info.KeyContainerName;
                    p.KeyNumber = (int)info.KeyNumber;
                    p.Flags = CspProviderFlags.UseExistingKey;
                    if (info.MachineKeyStore) p.Flags |= CspProviderFlags.UseMachineKeyStore;
                    using (RSACryptoServiceProvider again = new RSACryptoServiceProvider(p)) return again.SignHash(hash, oid);
                }
                catch (CryptographicException ex) { throw new GraphException("The certificate key could not sign: " + ex.Message); }
            }
        }

        // CurrentUser\My, then LocalMachine\My. null when there is none with this thumbprint.
        public static X509Certificate2 FindInStore(string thumbprint)
        {
            string t = AppSignInInfo.CleanThumbprint(thumbprint);
            foreach (StoreLocation where in new StoreLocation[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
            {
                X509Store store = new X509Store(StoreName.My, where);
                try
                {
                    store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                    X509Certificate2Collection found = store.Certificates.Find(X509FindType.FindByThumbprint, t, false);
                    if (found.Count > 0) return found[0];
                }
                catch (CryptographicException) { }
                finally { store.Close(); }
            }
            return null;
        }
    }

    // A token of the app itself. It has no user and no refresh token: a new one is asked for when this one runs out.
    public sealed class AppCredential : ITokenSource
    {
        public const string Scope = "https://graph.microsoft.com/.default";
        public const string Permissions = "DeviceManagementApps.ReadWrite.All and Group.Read.All";

        readonly AppSignInInfo info;
        readonly ITokenEndpoint endpoint;
        readonly Func<string, X509Certificate2> findCertificate;
        readonly Func<DateTime> clock;
        readonly object sync = new object();
        string token, tenantId;
        DateTime expires;

        public AppCredential(AppSignInInfo info, ITokenEndpoint endpoint, Func<string, X509Certificate2> findCertificate, Func<DateTime> clock)
        {
            if (info == null) throw new ArgumentNullException("info");
            this.info = info;
            this.endpoint = endpoint;
            this.findCertificate = findCertificate ?? ClientAssertion.FindInStore;
            this.clock = clock ?? new Func<DateTime>(delegate () { return DateTime.UtcNow; });
        }

        public string TenantId
        {
            get { lock (sync) return tenantId ?? (Guids.IsGuid(info.Tenant) ? Guids.Clean(info.Tenant) : null); }
        }

        public string Upn { get { return "app " + info.ClientId; } }

        public void ExpireAccessToken()
        {
            lock (sync) token = null;
        }

        public string AccessToken()
        {
            lock (sync)
            {
                if (token != null && clock().AddMinutes(5) < expires) return token;
                string problem = info.Problem();
                if (problem != null) throw new GraphException(problem);
                string url = SignInConfig.Authority(info.Tenant) + "token";
                StringBuilder form = new StringBuilder("grant_type=client_credentials");
                form.Append("&client_id=").Append(Uri.EscapeDataString(info.ClientId));
                form.Append("&scope=").Append(Uri.EscapeDataString(Scope));
                if (info.Method == AppSignInInfo.Secret) form.Append("&client_secret=").Append(Uri.EscapeDataString(info.ClientSecret));
                else
                {
                    X509Certificate2 cert = findCertificate(info.Thumbprint);
                    if (cert == null) throw new GraphException("The certificate " + info.Thumbprint + " is not in the Personal store of this user or of this PC.");
                    if (cert.NotAfter.ToUniversalTime() < clock()) throw new GraphException("The certificate " + info.Thumbprint + " has expired.");
                    form.Append("&client_assertion_type=").Append(Uri.EscapeDataString("urn:ietf:params:oauth:client-assertion-type:jwt-bearer"));
                    form.Append("&client_assertion=").Append(Uri.EscapeDataString(ClientAssertion.Create(cert, info.ClientId, url, clock(), Guid.NewGuid().ToString())));
                }

                Dictionary<string, object> r = endpoint.Post(url, form.ToString());
                string got = Str(r, "access_token");
                if (string.IsNullOrEmpty(got)) throw new GraphException(Explain(Str(r, "error"), Str(r, "error_description")));
                token = got;
                long? seconds = Json.Long(Json.Get(r, "expires_in"));
                expires = clock().AddSeconds(seconds ?? 3600);
                tenantId = TokenClaims.Parse(got).TenantId ?? tenantId;
                return token;
            }
        }

        string Explain(string error, string description)
        {
            string d = description ?? error ?? "";
            if (d.Contains("AADSTS7000215")) return "The client secret is wrong. Enter the value of the secret, not its ID.";
            if (d.Contains("AADSTS7000222")) return "The client secret has expired. Make a new one in the app registration.";
            if (d.Contains("AADSTS700027")) return "Entra ID does not accept the certificate. Upload its .cer file to the app registration.";
            if (d.Contains("AADSTS700016")) return "The app (client ID) was not found in this tenant.";
            if (d.Contains("AADSTS90002")) return "The tenant was not found.";
            // Never give the secret back, whatever the service sends.
            if (!string.IsNullOrEmpty(info.ClientSecret)) d = d.Replace(info.ClientSecret, "***");
            string plain = GraphErrors.Plain(d, 250);
            return "The app could not sign in." + (plain == null ? "" : " " + plain);
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v = Json.Get(d, key);
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }
    }
}
