namespace PackVice
{
    using System;
    using System.Globalization;
    using System.Net;
    using System.Text.RegularExpressions;

    // What GitHub answered when it did not give the release, so the reason can be tested without a network.
    public sealed class UpdateReply
    {
        public int Status;
        public string Reason;
        public string Body;
        public string RateRemaining, RateReset, RetryAfter;
    }

    // Thrown by the fetch when GitHub answered with a failing status: a WebException that keeps the answer.
    public sealed class UpdateReplyException : WebException
    {
        public readonly UpdateReply Reply;

        public UpdateReplyException(UpdateReply reply) : base("GitHub answered with " + (reply == null ? 0 : reply.Status).ToString(CultureInfo.InvariantCulture) + ".")
        {
            Reply = reply ?? new UpdateReply();
        }
    }

    // Why a check failed, in plain words, with the exact status for the details line.
    public sealed class UpdateFailure
    {
        public string Text;
        public string Detail;
        // GitHub asked PackVice to wait: not an error, the check comes again after RetryUtc.
        public bool Wait;
        public DateTime RetryUtc;
    }

    public static class UpdateReasons
    {
        public const string NoRelease = "No release has been published yet.";
        public const string NotReached = "GitHub could not be reached.";
        public const string ProxySignIn = "The proxy asked for a sign-in, so GitHub could not be reached.";
        public const string NotTrusted = "The connection to GitHub was not trusted. A proxy that inspects HTTPS may be in the way.";
        public const string NotFound = "github.com could not be found. Is this PC online?";
        public const string TimedOut = "GitHub did not answer in time.";

        // When GitHub gives no time, PackVice waits this long.
        public static readonly TimeSpan DefaultWait = TimeSpan.FromMinutes(15);
        // A longer time than this in a header is not believed.
        public static readonly TimeSpan LongestWait = TimeSpan.FromHours(24);

        // "10:42" in local time.
        public static string Clock(DateTime utc)
        {
            DateTime u = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            return u.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        public static string WaitText(DateTime retryUtc)
        {
            return "GitHub asked PackVice to wait. It checks again after " + Clock(retryUtc) + ".";
        }

        // X-RateLimit-Reset: seconds since 1970 (UTC). Null when it is missing or makes no sense.
        public static DateTime? ParseReset(string header, DateTime nowUtc)
        {
            long secs;
            if (string.IsNullOrEmpty(header) || !long.TryParse(header.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out secs) || secs <= 0 || secs > 253402300799L) return null;
            DateTime t = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(secs);
            return t - nowUtc > LongestWait ? (DateTime?)null : t;
        }

        // Retry-After: a number of seconds, or a date.
        public static DateTime? ParseRetryAfter(string header, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(header)) return null;
            string h = header.Trim();
            long secs;
            DateTime t;
            if (long.TryParse(h, NumberStyles.Integer, CultureInfo.InvariantCulture, out secs))
            {
                if (secs < 0 || secs > 86400 * 2) return null;
                t = nowUtc.AddSeconds(secs);
            }
            else if (DateTime.TryParse(h, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) t = DateTime.SpecifyKind(t, DateTimeKind.Utc);
            else return null;
            return t - nowUtc > LongestWait ? (DateTime?)null : t;
        }

        // True for a limit of GitHub: 429, or 403 with no calls left or a body that says so.
        public static bool IsRateLimit(int code, string remaining, string body)
        {
            if (code == 429) return true;
            if (code != 403) return false;
            if (remaining != null && remaining.Trim() == "0") return true;
            return (body ?? "").IndexOf("rate limit", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // The time of the next try: the later of Retry-After and X-RateLimit-Reset, or a default when GitHub gives none.
        public static DateTime RetryAt(string reset, string retryAfter, DateTime nowUtc)
        {
            DateTime? a = ParseReset(reset, nowUtc), b = ParseRetryAfter(retryAfter, nowUtc);
            DateTime t = nowUtc + DefaultWait;
            bool any = false;
            if (a.HasValue) { t = a.Value; any = true; }
            if (b.HasValue && (!any || b.Value > t)) { t = b.Value; any = true; }
            return any && t > nowUtc ? t : nowUtc + DefaultWait;
        }

        // Automatic checks wait for the time GitHub gave; Check now may always try.
        public static bool ShouldSkip(DateTime? waitUntilUtc, DateTime nowUtc, bool manual)
        {
            // A wait further away than GitHub ever asks for comes from a clock that was wrong when it was stored: ignored.
            return !manual && waitUntilUtc.HasValue && nowUtc < waitUntilUtc.Value && waitUntilUtc.Value - nowUtc <= LongestWait;
        }

        public static UpdateFailure ForReply(UpdateReply a, DateTime nowUtc)
        {
            int code = a.Status;
            UpdateFailure f = new UpdateFailure();
            string head = "ProtocolError " + code.ToString(CultureInfo.InvariantCulture);
            if (code == 404) { f.Text = NoRelease; f.Detail = head; return f; }
            if (IsRateLimit(code, a.RateRemaining, a.Body))
            {
                f.Wait = true;
                f.RetryUtc = RetryAt(a.RateReset, a.RetryAfter, nowUtc);
                f.Text = WaitText(f.RetryUtc);
                f.Detail = head + " rate limit";
                return f;
            }
            if (code == 407) { f.Text = ProxySignIn; f.Detail = head; return f; }
            string reason = (a.Reason ?? "").Trim();
            if (reason.Length == 0) reason = Enum.IsDefined(typeof(HttpStatusCode), code) ? Regex.Replace(((HttpStatusCode)code).ToString(), "(?<=[a-z])(?=[A-Z])", " ") : "";
            f.Text = "GitHub answered with " + code.ToString(CultureInfo.InvariantCulture) + (reason.Length > 0 ? " " + reason : "") + ".";
            f.Detail = head;
            return f;
        }

        public static UpdateFailure ForStatus(WebExceptionStatus status)
        {
            UpdateFailure f = new UpdateFailure();
            f.Detail = status.ToString();
            switch (status)
            {
                case WebExceptionStatus.TrustFailure:
                case WebExceptionStatus.SecureChannelFailure: f.Text = NotTrusted; break;
                case WebExceptionStatus.NameResolutionFailure:
                case WebExceptionStatus.ProxyNameResolutionFailure: f.Text = NotFound; break;
                case WebExceptionStatus.Timeout: f.Text = TimedOut; break;
                default: f.Text = NotReached; break;
            }
            return f;
        }

        public static UpdateFailure ForException(Exception ex)
        {
            WebException we = ex as WebException;
            if (we != null) return ForStatus(we.Status);
            UpdateFailure f = new UpdateFailure();
            f.Text = NotReached;
            f.Detail = ex == null ? "Error" : ex.GetType().Name;
            return f;
        }
    }
}
