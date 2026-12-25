namespace PackVice
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;

    // A blueprint to and from a .pvblueprint file (schema packvice.blueprint/1). Rules and assignments have the same
    // shape as in a library file. Keys this version does not know are written back.
    public static class BlueprintJson
    {
        public const string Schema = "packvice.blueprint/1";

        static readonly string[] TopKeys =
        {
            "schema", "id", "name", "namePattern", "publisher", "owner", "developer", "informationUrl", "privacyUrl", "notes",
            "msiManufacturer", "psadt", "intune", "detection", "outputFolder", "certThumbprint", "pilot"
        };
        static readonly string[] PsadtKeys = { "vendor", "author", "logo" };
        static readonly string[] IntuneKeys =
        {
            "context", "restart", "maxRunMinutes", "returnCodes", "architectures", "minimumWindows", "requirements",
            "assignments", "notifications"
        };
        static readonly string[] PilotKeys = { "groupId", "groupName", "days" };

        public static string Write(Blueprint b)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Str("schema", Schema);
            w.Str("id", b.Id);
            w.Str("name", b.Name);
            Str(w, "namePattern", b.NamePattern);
            Str(w, "publisher", b.Publisher);
            Str(w, "owner", b.Owner);
            Str(w, "developer", b.Developer);
            Str(w, "informationUrl", b.InformationUrl);
            Str(w, "privacyUrl", b.PrivacyUrl);
            Str(w, "notes", b.Notes);
            Str(w, "msiManufacturer", b.MsiManufacturer);

            w.Begin("psadt");
            Str(w, "vendor", b.PsadtVendor);
            Str(w, "author", b.PsadtAuthor);
            Str(w, "logo", b.PsadtLogo);
            Extra(w, b.PsadtExtra);
            w.End();

            w.Begin("intune");
            if (b.Context.HasValue) w.Str("context", b.Context.Value.ToString());
            if (b.Restart.HasValue) w.Str("restart", b.Restart.Value.ToString());
            if (b.MaxRunMinutes > 0) w.Num("maxRunMinutes", (long)b.MaxRunMinutes);
            if (b.ReturnCodes.Count > 0 || b.Assignments.Count > 0)
            {
                // The library writer of a template, so return codes and assignments look the same in both files.
                AppPackage p = new AppPackage();
                p.ReturnCodes = b.ReturnCodes;
                p.Assignments = b.Assignments;
                JsonWriter t = new JsonWriter(true);
                LibraryJson.WriteTemplate(t, null, p);
                Dictionary<string, object> d = (Dictionary<string, object>)Json.Parse(t.ToString());
                if (b.ReturnCodes.Count > 0) Value(w, "returnCodes", Json.Get(d, "returnCodes"));
                if (b.Assignments.Count > 0) Value(w, "assignments", Json.Get(d, "assignments"));
            }
            Str(w, "architectures", b.Architectures);
            Str(w, "minimumWindows", b.MinimumWindows);
            if (b.Requirements.Count > 0) LibraryJson.WriteRules(w, "requirements", b.Requirements);
            Str(w, "notifications", b.Notifications);
            Extra(w, b.IntuneExtra);
            w.End();

            Str(w, "detection", b.Detection);
            Str(w, "outputFolder", b.OutputFolder);
            Str(w, "certThumbprint", b.CertThumbprint);

            w.Begin("pilot");
            Str(w, "groupId", b.PilotGroupId);
            Str(w, "groupName", b.PilotGroupName);
            if (b.PilotDays > 0) w.Num("days", (long)b.PilotDays);
            Extra(w, b.PilotExtra);
            w.End();

            Extra(w, b.Extra);
            w.End();
            return w.ToString();
        }

        // Throws FormatException with a text for the user.
        public static Blueprint Read(string json)
        {
            Dictionary<string, object> d = Json.Parse((json ?? "").TrimStart('\uFEFF')) as Dictionary<string, object>;
            if (d == null) throw new FormatException("The file is not a JSON object.");
            string schema = LibraryJson.Str(d, "schema");
            if (schema == null || !schema.StartsWith("packvice.blueprint/", StringComparison.Ordinal)) throw new FormatException("The file is not a PackVice blueprint.");
            if (schema != Schema && !schema.StartsWith(Schema + ".", StringComparison.Ordinal))
                throw new FormatException("The blueprint was made by a newer PackVice (" + schema + ").");
            Blueprint b = new Blueprint();
            b.Id = LibraryJson.Str(d, "id");
            b.Name = LibraryJson.Str(d, "name");
            if (string.IsNullOrWhiteSpace(b.Name)) throw new FormatException("The blueprint has no name.");
            b.NamePattern = LibraryJson.Str(d, "namePattern");
            b.Publisher = LibraryJson.Str(d, "publisher");
            b.Owner = LibraryJson.Str(d, "owner");
            b.Developer = LibraryJson.Str(d, "developer");
            b.InformationUrl = LibraryJson.Str(d, "informationUrl");
            b.PrivacyUrl = LibraryJson.Str(d, "privacyUrl");
            b.Notes = LibraryJson.Str(d, "notes");
            b.MsiManufacturer = LibraryJson.Str(d, "msiManufacturer");

            Dictionary<string, object> s = Part(d, "psadt");
            b.PsadtVendor = LibraryJson.Str(s, "vendor");
            b.PsadtAuthor = LibraryJson.Str(s, "author");
            b.PsadtLogo = LibraryJson.Str(s, "logo");
            b.PsadtExtra = LibraryJson.Unknown(s, PsadtKeys);

            Dictionary<string, object> i = Part(d, "intune");
            if (i != null)
            {
                InstallContext context;
                RestartBehavior restart;
                if (Enum.TryParse<InstallContext>(LibraryJson.Str(i, "context"), true, out context) && Enum.IsDefined(typeof(InstallContext), context)) b.Context = context;
                if (Enum.TryParse<RestartBehavior>(LibraryJson.Str(i, "restart"), true, out restart) && Enum.IsDefined(typeof(RestartBehavior), restart)) b.Restart = restart;
                b.MaxRunMinutes = Math.Max(0, Math.Min(1440, LibraryJson.Int(i, "maxRunMinutes", 0)));
                AppPackage p = LibraryJson.ReadPackage(i);
                // A package without codes has the standard ones; a blueprint without them has none.
                if (Json.Get(i, "returnCodes") != null) b.ReturnCodes = p.ReturnCodes;
                b.Requirements = p.Requirements;
                b.Assignments = p.Assignments;
                b.Architectures = LibraryJson.Str(i, "architectures");
                b.MinimumWindows = LibraryJson.Str(i, "minimumWindows");
                b.Notifications = LibraryJson.Str(i, "notifications");
                b.IntuneExtra = LibraryJson.Unknown(i, IntuneKeys);
            }

            b.Detection = LibraryJson.Str(d, "detection");
            b.OutputFolder = LibraryJson.Str(d, "outputFolder");
            b.CertThumbprint = LibraryJson.Str(d, "certThumbprint");

            Dictionary<string, object> pilot = Part(d, "pilot");
            b.PilotGroupId = LibraryJson.Str(pilot, "groupId");
            b.PilotGroupName = LibraryJson.Str(pilot, "groupName");
            b.PilotDays = Math.Max(0, LibraryJson.Int(pilot, "days", 0));
            b.PilotExtra = LibraryJson.Unknown(pilot, PilotKeys);

            b.Extra = LibraryJson.Unknown(d, TopKeys);
            return b;
        }

        static Dictionary<string, object> Part(Dictionary<string, object> d, string key)
        {
            return Json.Get(d, key) as Dictionary<string, object>;
        }

        static void Str(JsonWriter w, string key, string value)
        {
            if (!string.IsNullOrEmpty(value)) w.Str(key, value);
        }

        static void Extra(JsonWriter w, Dictionary<string, object> extra)
        {
            if (extra == null) return;
            foreach (KeyValuePair<string, object> kv in extra) Value(w, kv.Key, kv.Value);
        }

        // Any parsed JSON value, of any size.
        static void Value(JsonWriter w, string key, object v)
        {
            IDictionary<string, object> map = v as IDictionary<string, object>;
            IList list = v as IList;
            if (v == null) w.Null(key);
            else if (v is string) w.Str(key, (string)v);
            else if (v is bool) w.Bool(key, (bool)v);
            else if (v is long) w.Num(key, (long)v);
            else if (v is double) w.Num(key, (double)v);
            else if (map != null)
            {
                w.Begin(key);
                foreach (KeyValuePair<string, object> kv in map) Value(w, kv.Key, kv.Value);
                w.End();
            }
            else if (list != null)
            {
                w.BeginArray(key);
                foreach (object o in list) Value(w, null, o);
                w.End();
            }
            else w.Str(key, Convert.ToString(v, CultureInfo.InvariantCulture));
        }
    }
}
