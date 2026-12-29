using System;
using System.Collections.Generic;
using System.Globalization;

namespace RouletteDeluxe
{
    internal sealed class BallySetupAuditEvent
    {
        public bool completed;
        public string result;
        public string page;
        public string fields;
        public long utcTicks;

        // Stored in bally_setup_events.detail. The row's utc_ticks is the
        // authoritative instant; the ISO text keeps the same UTC time visible
        // alongside page and changed field names.
        public string Detail
        {
            get
            {
                string utc = new DateTime(utcTicks, DateTimeKind.Utc)
                    .ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
                return "utc=" + utc + "; page=" + (page ?? "") + "; fields=" + (fields ?? "");
            }
        }
    }

    // Pure per-page baseline/draft tracker for setup audit events. Deferred
    // fields go through StageDraft then CommitDraft only after persistence
    // succeeded; immediate settings use CommitImmediate after their actual
    // commit. Redraws and subpanel view switches do not call into this tracker.
    internal sealed class BallySetupAuditTracker
    {
        private sealed class PageAudit
        {
            public string page;
            public readonly Dictionary<string, string> originals =
                new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly Dictionary<string, string> drafts =
                new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private readonly Dictionary<string, PageAudit> pages =
            new Dictionary<string, PageAudit>(StringComparer.Ordinal);

        private PageAudit Ensure(string page)
        {
            if (string.IsNullOrEmpty(page)) return null;
            PageAudit audit;
            if (!pages.TryGetValue(page, out audit))
            {
                audit = new PageAudit { page = page };
                pages[page] = audit;
            }
            return audit;
        }

        private static List<string> SortedFields(IEnumerable<string> fields)
        {
            List<string> list = new List<string>();
            if (fields != null)
            {
                foreach (string field in fields)
                    if (!string.IsNullOrEmpty(field) && !list.Contains(field)) list.Add(field);
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static List<string> DraftFields(PageAudit audit)
        {
            return SortedFields(audit.drafts.Keys);
        }

        private static BallySetupAuditEvent Event(bool completed, string page,
            IList<string> fields, long utcTicks)
        {
            return new BallySetupAuditEvent
            {
                completed = completed,
                result = completed ? "Game Setup Completed" : "Game Setup Not Completed",
                page = page,
                fields = string.Join(",", new List<string>(fields).ToArray()),
                utcTicks = utcTicks
            };
        }

        public void BeginPage(string page)
        {
            Ensure(page);
        }

        public void SetOriginal(string page, string field, string value)
        {
            PageAudit audit = Ensure(page);
            if (audit == null || string.IsNullOrEmpty(field)) return;
            string original = value ?? "";
            audit.originals[field] = original;
            string draft;
            if (audit.drafts.TryGetValue(field, out draft) &&
                string.Equals(draft, original, StringComparison.Ordinal))
                audit.drafts.Remove(field);
        }

        public void StageDraft(string page, string field, string originalValue, string draftValue)
        {
            PageAudit audit = Ensure(page);
            if (audit == null || string.IsNullOrEmpty(field)) return;
            string original = originalValue ?? "";
            string draft = draftValue ?? "";
            audit.originals[field] = original;
            if (string.Equals(original, draft, StringComparison.Ordinal))
                audit.drafts.Remove(field);
            else
                audit.drafts[field] = draft;
        }

        // Clock Setup computes its changed fields from the committed/draft
        // instants and zones; replace the page's draft set as a whole so a
        // field edited back to its original value disappears immediately.
        public void SyncDraftFields(string page, IEnumerable<string> changedFields)
        {
            PageAudit audit = Ensure(page);
            if (audit == null) return;
            audit.drafts.Clear();
            foreach (string field in SortedFields(changedFields))
            {
                audit.originals[field] = "";
                audit.drafts[field] = "changed";
            }
        }

        public bool HasDirtyFields(string page)
        {
            PageAudit audit;
            return !string.IsNullOrEmpty(page) && pages.TryGetValue(page, out audit) &&
                audit.drafts.Count > 0;
        }

        public List<string> ChangedFields(string page)
        {
            PageAudit audit;
            if (string.IsNullOrEmpty(page) || !pages.TryGetValue(page, out audit))
                return new List<string>();
            return DraftFields(audit);
        }

        public BallySetupAuditEvent CommitDraft(string page, long utcTicks)
        {
            PageAudit audit = Ensure(page);
            if (audit == null) return null;
            List<string> fields = DraftFields(audit);
            if (fields.Count == 0) return null;
            foreach (string field in new List<string>(audit.drafts.Keys))
                audit.originals[field] = audit.drafts[field];
            audit.drafts.Clear();
            return Event(true, page, fields, utcTicks);
        }

        public BallySetupAuditEvent CommitImmediate(string page, string field,
            string oldValue, string newValue, long utcTicks)
        {
            if (string.IsNullOrEmpty(page) || string.IsNullOrEmpty(field)) return null;
            if (string.Equals(oldValue ?? "", newValue ?? "", StringComparison.Ordinal))
                return null;
            PageAudit audit = Ensure(page);
            audit.originals[field] = newValue ?? "";
            audit.drafts.Remove(field);
            return Event(true, page, new List<string> { field }, utcTicks);
        }

        // Leaving discards every remaining draft. An override is used by Clock
        // Setup because its own state is the source of truth for dirty fields.
        public BallySetupAuditEvent LeavePage(string page, long utcTicks,
            IEnumerable<string> overrideFields = null)
        {
            PageAudit audit = Ensure(page);
            if (audit == null) return null;
            List<string> fields = overrideFields != null
                ? SortedFields(overrideFields) : DraftFields(audit);
            audit.drafts.Clear();
            if (fields.Count == 0) return null;
            return Event(false, page, fields, utcTicks);
        }
    }
}
