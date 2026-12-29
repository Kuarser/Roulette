using System;
using System.Collections.Generic;
using System.Globalization;

namespace RouletteDeluxe
{
    internal enum BallyClockZoneKind
    {
        Local,
        Region,
        FixedOffset
    }

    // A clock zone is either the device-local scope, an IANA region with
    // daylight-saving rules, or a fixed offset with no daylight saving. The
    // distinction is persisted so a region offset is never applied twice.
    internal interface IBallyClockZone
    {
        string Id { get; }
        string Label { get; }
        string DisplayName { get; }
        BallyClockZoneKind Kind { get; }
        bool Available { get; }
        string UnavailableReason { get; }
        TimeSpan OffsetAt(DateTime utc);
        DateTime ToWall(DateTime utc);
        bool TryWallToUtc(DateTime wall, out DateTime utc, out string error);
    }

    internal static class BallyClockMath
    {
        public static DateTime AsUtc(DateTime value)
        {
            if (value.Kind == DateTimeKind.Utc) return value;
            if (value.Kind == DateTimeKind.Local) return value.ToUniversalTime();
            return DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }

        public static long ClampTicks(long ticks)
        {
            if (ticks < DateTime.MinValue.Ticks) return DateTime.MinValue.Ticks;
            if (ticks > DateTime.MaxValue.Ticks) return DateTime.MaxValue.Ticks;
            return ticks;
        }

        public static long AddClamped(long left, long delta)
        {
            if (delta > 0 && left > DateTime.MaxValue.Ticks - delta) return DateTime.MaxValue.Ticks;
            if (delta < 0 && left < DateTime.MinValue.Ticks - delta) return DateTime.MinValue.Ticks;
            return left + delta;
        }

        public static DateTime UtcFromTicks(long ticks)
        {
            return new DateTime(ClampTicks(ticks), DateTimeKind.Utc);
        }

        public static string FormatOffset(TimeSpan offset)
        {
            long totalMinutes = (long)Math.Round(offset.TotalMinutes);
            string sign = totalMinutes < 0 ? "-" : "+";
            long minutes = totalMinutes < 0 ? -totalMinutes : totalMinutes;
            return "UTC" + sign + (minutes / 60).ToString("D2", CultureInfo.InvariantCulture) +
                ":" + (minutes % 60).ToString("D2", CultureInfo.InvariantCulture);
        }
    }

    internal sealed class BallyFixedOffsetClockZone : IBallyClockZone
    {
        private readonly TimeSpan offset;

        public BallyFixedOffsetClockZone(string id, string label, string displayName, int offsetMinutes)
        {
            Id = id;
            Label = label;
            DisplayName = displayName;
            Kind = BallyClockZoneKind.FixedOffset;
            offset = TimeSpan.FromMinutes(offsetMinutes);
        }

        public string Id { get; private set; }
        public string Label { get; private set; }
        public string DisplayName { get; private set; }
        public BallyClockZoneKind Kind { get; private set; }
        public bool Available { get { return true; } }
        public string UnavailableReason { get { return null; } }

        public TimeSpan OffsetAt(DateTime utc)
        {
            return offset;
        }

        public DateTime ToWall(DateTime utc)
        {
            DateTime instant = BallyClockMath.AsUtc(utc);
            long ticks = BallyClockMath.AddClamped(instant.Ticks, offset.Ticks);
            return new DateTime(ticks, DateTimeKind.Unspecified);
        }

        public bool TryWallToUtc(DateTime wall, out DateTime utc, out string error)
        {
            error = null;
            long ticks = BallyClockMath.AddClamped(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified).Ticks, -offset.Ticks);
            utc = new DateTime(ticks, DateTimeKind.Utc);
            return true;
        }
    }

    internal sealed class BallyRegionClockZone : IBallyClockZone
    {
        private readonly TimeZoneInfo zone;

        public BallyRegionClockZone(string id, string label, string displayName,
            BallyClockZoneKind kind, TimeZoneInfo zone)
        {
            Id = id;
            Label = label;
            DisplayName = displayName;
            Kind = kind;
            this.zone = zone;
        }

        public string Id { get; private set; }
        public string Label { get; private set; }
        public string DisplayName { get; private set; }
        public BallyClockZoneKind Kind { get; private set; }
        public bool Available { get { return zone != null; } }
        public string UnavailableReason
        {
            get { return zone == null ? "Region time zone rules are unavailable on this runtime" : null; }
        }

        public TimeZoneInfo Info { get { return zone; } }

        public TimeSpan OffsetAt(DateTime utc)
        {
            if (zone == null) throw new InvalidOperationException(UnavailableReason);
            DateTime instant = BallyClockMath.AsUtc(utc);
            return zone.GetUtcOffset(instant);
        }

        public DateTime ToWall(DateTime utc)
        {
            TimeSpan offset = OffsetAt(utc);
            long ticks = BallyClockMath.AddClamped(BallyClockMath.AsUtc(utc).Ticks, offset.Ticks);
            return new DateTime(ticks, DateTimeKind.Unspecified);
        }

        public bool TryWallToUtc(DateTime wall, out DateTime utc, out string error)
        {
            utc = default(DateTime);
            if (zone == null)
            {
                error = UnavailableReason;
                return false;
            }
            DateTime localWall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            try
            {
                if (zone.IsInvalidTime(localWall))
                {
                    error = "The time does not exist in " + DisplayName + " (daylight-saving gap).";
                    return false;
                }
                TimeSpan offset;
                if (zone.IsAmbiguousTime(localWall))
                {
                    // Repeated wall time during fall-back: choose standard time
                    // (the smaller UTC offset) so the result is deterministic.
                    TimeSpan[] choices = zone.GetAmbiguousTimeOffsets(localWall);
                    offset = choices[0];
                    for (int i = 1; i < choices.Length; ++i)
                        if (choices[i] < offset) offset = choices[i];
                }
                else
                {
                    offset = zone.GetUtcOffset(localWall);
                }
                utc = new DateTime(BallyClockMath.AddClamped(localWall.Ticks, -offset.Ticks), DateTimeKind.Utc);
                error = null;
                return true;
            }
            catch (ArgumentException e)
            {
                error = "Time zone conversion failed: " + e.Message;
                return false;
            }
        }
    }

    internal sealed class BallyClockZoneCatalog
    {
        private readonly IBallyClockZone local;
        private readonly List<IBallyClockZone> zones;
        private readonly Dictionary<string, IBallyClockZone> byId;

        public BallyClockZoneCatalog(IBallyClockZone localZone, IEnumerable<IBallyClockZone> regionAndFixedZones)
        {
            if (localZone == null) throw new ArgumentNullException("localZone");
            local = localZone;
            zones = new List<IBallyClockZone>();
            byId = new Dictionary<string, IBallyClockZone>(StringComparer.Ordinal);
            byId[local.Id] = local;
            if (regionAndFixedZones != null)
            {
                foreach (IBallyClockZone zone in regionAndFixedZones)
                {
                    if (zone == null) continue;
                    zones.Add(zone);
                    byId[zone.Id] = zone;
                }
            }
        }

        public IBallyClockZone Local { get { return local; } }
        public int Count { get { return zones.Count; } }

        public IBallyClockZone At(int index)
        {
            return index >= 0 && index < zones.Count ? zones[index] : null;
        }

        public IBallyClockZone Resolve(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            IBallyClockZone zone;
            return byId.TryGetValue(id, out zone) ? zone : null;
        }

        public int IndexOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            if (id == local.Id) return -1;
            for (int i = 0; i < zones.Count; ++i)
                if (zones[i].Id == id) return i;
            return -1;
        }

        public static string KindLabel(IBallyClockZone zone, DateTime utc)
        {
            if (zone == null) return "Unavailable";
            if (!zone.Available) return "Region time zone unavailable: " + (zone.UnavailableReason ?? "rules missing");
            string scope;
            if (zone.Kind == BallyClockZoneKind.FixedOffset) scope = "Fixed offset (no DST)";
            else if (zone.Kind == BallyClockZoneKind.Region) scope = "Region time zone (DST rules apply)";
            else scope = "Local clock scope (device time zone)";
            return scope + " · " + BallyClockMath.FormatOffset(zone.OffsetAt(utc));
        }

        private static TimeZoneInfo FindFirst(string ianaId, string windowsId)
        {
            if (!string.IsNullOrEmpty(ianaId))
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(ianaId); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
                catch (System.Security.SecurityException) { }
            }
            if (!string.IsNullOrEmpty(windowsId))
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(windowsId); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
                catch (System.Security.SecurityException) { }
            }
            return null;
        }

        private static IBallyClockZone Region(string ianaId, string windowsId, string label)
        {
            TimeZoneInfo info = FindFirst(ianaId, windowsId);
            return new BallyRegionClockZone("Region:" + ianaId, label, ianaId,
                BallyClockZoneKind.Region, info);
        }

        public static BallyClockZoneCatalog CreateSystem()
        {
            TimeZoneInfo localInfo = null;
            try { localInfo = TimeZoneInfo.Local; }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
            IBallyClockZone localZone = new BallyRegionClockZone("Local", "Local", "Local",
                BallyClockZoneKind.Local, localInfo);
            // The order matches the legacy bally.clock.timezone_index.v1 values
            // so a pre-existing preference migrates to the same region.
            var list = new List<IBallyClockZone>
            {
                Region("Africa/Johannesburg", "South Africa Standard Time", "Africa"),
                Region("Asia/Shanghai", "China Standard Time", "Asia"),
                Region("Australia/Sydney", "AUS Eastern Standard Time", "Australia"),
                Region("America/Toronto", "Eastern Standard Time", "Canada"),
                Region("America/Puerto_Rico", "Atlantic Standard Time", "Caribbean"),
                Region("Europe/Berlin", "W. Europe Standard Time", "Europe"),
                Region("Europe/Moscow", "Russian Standard Time", "Russia"),
                Region("America/Sao_Paulo", "E. South America Standard Time", "South_America"),
                Region("America/Los_Angeles", "Pacific Standard Time", "US"),
                new BallyFixedOffsetClockZone("Fixed:UTC", "UTC", "UTC", 0),
                new BallyFixedOffsetClockZone("Fixed:+00:30", "UTC+0.30", "UTC+0.30", 30)
            };
            return new BallyClockZoneCatalog(localZone, list);
        }

        public static BallyClockZoneCatalog CreateForTests(IBallyClockZone localZone,
            params IBallyClockZone[] regionAndFixedZones)
        {
            return new BallyClockZoneCatalog(localZone, regionAndFixedZones);
        }
    }

    internal sealed class BallyClockSetting
    {
        public long skewTicks;
        public string zoneId = "Local";

        public BallyClockSetting()
        {
        }

        public BallyClockSetting(long skewTicks, string zoneId)
        {
            this.skewTicks = skewTicks;
            this.zoneId = zoneId ?? "Local";
        }

        public BallyClockSetting Clone()
        {
            return new BallyClockSetting(skewTicks, zoneId);
        }

        // Both time and zone live in one preference value so Set cannot persist
        // one half of the setting without the other.
        public string Serialize()
        {
            return "v2|" + skewTicks.ToString(CultureInfo.InvariantCulture) + "|" + (zoneId ?? "");
        }

        public static bool TryParse(string raw, out BallyClockSetting setting)
        {
            setting = null;
            if (string.IsNullOrEmpty(raw)) return false;
            string[] parts = raw.Split('|');
            if (parts.Length != 3 || parts[0] != "v2") return false;
            long skew;
            if (!long.TryParse(parts[1], NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out skew))
                return false;
            if (skew < -DateTime.MaxValue.Ticks || skew > DateTime.MaxValue.Ticks) return false;
            string zoneId = parts[2];
            if (string.IsNullOrEmpty(zoneId) || zoneId.Length > 128) return false;
            for (int i = 0; i < zoneId.Length; ++i)
                if (char.IsControl(zoneId[i]) || zoneId[i] == '|') return false;
            setting = new BallyClockSetting(skew, zoneId);
            return true;
        }
    }

    internal static class BallyClockMigration
    {
        // Legacy v1 stored an offset against device local wall time and applied
        // the selected zone into that offset. Convert once into a UTC skew plus
        // zone identity; the zone offset is then applied only by conversion.
        public static BallyClockSetting FromLegacyV1(string legacyOffsetRaw, int legacyZoneIndex,
            BallyClockZoneCatalog catalog, DateTime deviceUtcNow)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            DateTime deviceUtc = BallyClockMath.AsUtc(deviceUtcNow);
            long legacyOffset = 0;
            if (!long.TryParse(legacyOffsetRaw ?? "0", NumberStyles.Integer,
                CultureInfo.InvariantCulture, out legacyOffset))
                legacyOffset = 0;
            long legacyLimit = TimeSpan.FromDays(3650).Ticks;
            if (legacyOffset > legacyLimit) legacyOffset = legacyLimit;
            if (legacyOffset < -legacyLimit) legacyOffset = -legacyLimit;

            IBallyClockZone zone = catalog.At(legacyZoneIndex);
            if (zone == null || !zone.Available) zone = catalog.Local;
            if (legacyOffset == 0 && zone.Id == catalog.Local.Id)
                return new BallyClockSetting(0, zone.Id);
            TimeSpan localOffset = catalog.Local.OffsetAt(deviceUtc);
            long wallTicks = BallyClockMath.AddClamped(
                BallyClockMath.AddClamped(deviceUtc.Ticks, localOffset.Ticks), legacyOffset);
            DateTime legacyWall = new DateTime(wallTicks, DateTimeKind.Unspecified);
            DateTime targetUtc;
            string error;
            if (!zone.TryWallToUtc(legacyWall, out targetUtc, out error))
            {
                TimeSpan zoneOffset = zone.OffsetAt(deviceUtc);
                targetUtc = BallyClockMath.UtcFromTicks(BallyClockMath.AddClamped(
                    deviceUtc.Ticks, legacyOffset + localOffset.Ticks - zoneOffset.Ticks));
            }
            return new BallyClockSetting(targetUtc.Ticks - deviceUtc.Ticks, zone.Id);
        }
    }

    internal sealed class BallyClockPreview
    {
        public DateTime WallTime;
        public DateTime UtcTime;
        public string ZoneId;
        public string ZoneLabel;
        public string ZoneDisplayName;
        public BallyClockZoneKind ZoneKind;
        public string ZoneKindLabel;
        public bool IsDraft;
    }

    internal enum BallyClockCommitStatus
    {
        NoChange,
        Saved,
        Failed
    }

    internal sealed class BallyClockCommitResult
    {
        public BallyClockCommitStatus status;
        public List<string> fields = new List<string>();
        public string fieldsText = "";
        public string message;
        public BallyClockSetting setting;
    }

    internal sealed class BallyClockDiscardResult
    {
        public bool hadDraft;
        public bool discardedChanges;
        public List<string> fields = new List<string>();
        public string fieldsText = "";
    }

    // Pure draft state machine for Clock Setup. Callers supply device UTC and a
    // monotonic tick sample; persistence is a callback so failures are real
    // state transitions rather than assumed successes.
    internal sealed class BallyClockSetupState
    {
        private readonly BallyClockZoneCatalog catalog;
        private long committedSkewTicks;
        private string committedZoneId;
        private IBallyClockZone committedZone;

        private bool draftActive;
        private long anchorUtcTicks;
        private long anchorMonotonicTicks;
        private long deviceUtcAtAnchorTicks;
        private string draftZoneId;

        public BallyClockSetupState(BallyClockZoneCatalog catalog, BallyClockSetting committed)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (committed == null) committed = new BallyClockSetting();
            IBallyClockZone zone = catalog.Resolve(committed.zoneId);
            if (zone == null)
                throw new ArgumentException("Unknown clock zone: " + committed.zoneId, "committed");
            if (!zone.Available)
                throw new ArgumentException(zone.UnavailableReason, "committed");
            this.catalog = catalog;
            committedSkewTicks = committed.skewTicks;
            committedZoneId = zone.Id;
            committedZone = zone;
        }

        public BallyClockZoneCatalog Catalog { get { return catalog; } }
        public long CommittedSkewTicks { get { return committedSkewTicks; } }
        public string CommittedZoneId { get { return committedZoneId; } }
        public IBallyClockZone CommittedZone { get { return committedZone; } }
        public bool DraftActive { get { return draftActive; } }
        public string DraftZoneId { get { return draftActive ? draftZoneId : committedZoneId; } }
        public bool HasUnsavedChanges { get { return GetChangedFields().Count > 0; } }

        public BallyClockSetting CurrentSetting()
        {
            return new BallyClockSetting(committedSkewTicks, committedZoneId);
        }

        public BallyClockPreview Preview(DateTime deviceUtcNow, long monotonicTicks)
        {
            DateTime deviceUtc = BallyClockMath.AsUtc(deviceUtcNow);
            DateTime instant;
            IBallyClockZone zone;
            if (draftActive)
            {
                long elapsed = monotonicTicks > anchorMonotonicTicks
                    ? monotonicTicks - anchorMonotonicTicks : 0L;
                instant = BallyClockMath.UtcFromTicks(
                    BallyClockMath.AddClamped(anchorUtcTicks, elapsed));
                zone = ResolveDraftZone();
            }
            else
            {
                instant = BallyClockMath.UtcFromTicks(
                    BallyClockMath.AddClamped(deviceUtc.Ticks, committedSkewTicks));
                zone = committedZone;
            }
            DateTime wall = zone.ToWall(instant);
            return new BallyClockPreview
            {
                WallTime = wall,
                UtcTime = instant,
                ZoneId = zone.Id,
                ZoneLabel = zone.Label,
                ZoneDisplayName = zone.DisplayName,
                ZoneKind = zone.Kind,
                ZoneKindLabel = BallyClockZoneCatalog.KindLabel(zone, instant),
                IsDraft = draftActive
            };
        }

        public void BeginDraft(DateTime deviceUtcNow, long monotonicTicks)
        {
            EnsureDraft(deviceUtcNow, monotonicTicks);
        }

        public bool EditField(DateTime deviceUtcNow, long monotonicTicks,
            int field, int value, out string error)
        {
            error = null;
            if (field < 0 || field > 5)
            {
                error = "Unknown clock field.";
                return false;
            }
            string[] names = { "Hour", "Minute", "Second", "Day", "Month", "Year" };
            int min = 0, max = 59;
            if (field == 0) max = 23;
            else if (field == 3) { min = 1; max = 31; }
            else if (field == 4) { min = 1; max = 12; }
            else if (field == 5) { min = 1; max = 9999; }
            if (value < min || value > max)
            {
                error = names[field] + " must be " +
                    min.ToString("D2", CultureInfo.InvariantCulture) + "-" +
                    max.ToString("D2", CultureInfo.InvariantCulture) + ".";
                return false;
            }

            EnsureDraft(deviceUtcNow, monotonicTicks);
            DateTime wall = Preview(deviceUtcNow, monotonicTicks).WallTime;
            int year = wall.Year, month = wall.Month, day = wall.Day;
            int hour = wall.Hour, minute = wall.Minute, second = wall.Second;
            if (field == 0) hour = value;
            else if (field == 1) minute = value;
            else if (field == 2) second = value;
            else if (field == 3) day = value;
            else if (field == 4) month = value;
            else year = value;
            int daysInMonth = DateTime.DaysInMonth(year, month);
            if (day > daysInMonth)
            {
                error = "Day must be 01-" + daysInMonth.ToString("D2", CultureInfo.InvariantCulture) +
                    " for " + month.ToString("D2", CultureInfo.InvariantCulture) + "/" +
                    year.ToString("D4", CultureInfo.InvariantCulture) + ".";
                return false;
            }
            DateTime candidate;
            try
            {
                candidate = new DateTime(year, month, day, hour, minute, second,
                    DateTimeKind.Unspecified);
            }
            catch (ArgumentOutOfRangeException)
            {
                error = "The edited date and time is outside the supported calendar range.";
                return false;
            }
            IBallyClockZone zone = ResolveDraftZone();
            DateTime targetUtc;
            string conversionError;
            if (!zone.TryWallToUtc(candidate, out targetUtc, out conversionError))
            {
                error = conversionError;
                return false;
            }
            anchorUtcTicks = targetUtc.Ticks;
            anchorMonotonicTicks = monotonicTicks;
            deviceUtcAtAnchorTicks = BallyClockMath.AsUtc(deviceUtcNow).Ticks;
            return true;
        }

        public bool SelectZone(DateTime deviceUtcNow, long monotonicTicks, int index, out string error)
        {
            error = null;
            IBallyClockZone zone = catalog.At(index);
            if (zone == null)
            {
                error = "Unknown time zone.";
                return false;
            }
            if (!zone.Available)
            {
                error = zone.UnavailableReason ?? "Time zone unavailable.";
                return false;
            }
            EnsureDraft(deviceUtcNow, monotonicTicks);
            AdvanceDraftToNow(deviceUtcNow, monotonicTicks);
            draftZoneId = zone.Id;
            return true;
        }

        public bool ResetSeconds(DateTime deviceUtcNow, long monotonicTicks, out string error)
        {
            error = null;
            EnsureDraft(deviceUtcNow, monotonicTicks);
            AdvanceDraftToNow(deviceUtcNow, monotonicTicks);
            IBallyClockZone zone = ResolveDraftZone();
            DateTime wall = zone.ToWall(BallyClockMath.UtcFromTicks(anchorUtcTicks));
            DateTime candidate = new DateTime(wall.Year, wall.Month, wall.Day,
                wall.Hour, wall.Minute, 0, DateTimeKind.Unspecified);
            DateTime targetUtc;
            string conversionError;
            if (!zone.TryWallToUtc(candidate, out targetUtc, out conversionError))
            {
                error = conversionError;
                return false;
            }
            anchorUtcTicks = targetUtc.Ticks;
            anchorMonotonicTicks = monotonicTicks;
            deviceUtcAtAnchorTicks = BallyClockMath.AsUtc(deviceUtcNow).Ticks;
            return true;
        }

        public List<string> GetChangedFields()
        {
            List<string> fields = new List<string>();
            if (!draftActive) return fields;
            long committedAtAnchorTicks = BallyClockMath.AddClamped(
                deviceUtcAtAnchorTicks, committedSkewTicks);
            DateTime committedWall = committedZone.ToWall(
                BallyClockMath.UtcFromTicks(committedAtAnchorTicks));
            DateTime draftWall = ResolveDraftZone().ToWall(
                BallyClockMath.UtcFromTicks(anchorUtcTicks));
            bool instantDiffers = committedAtAnchorTicks != anchorUtcTicks;
            if (draftWall.Hour != committedWall.Hour) fields.Add("Hour");
            if (draftWall.Minute != committedWall.Minute) fields.Add("Minute");
            if (draftWall.Second != committedWall.Second) fields.Add("Second");
            if (draftWall.Day != committedWall.Day) fields.Add("Day");
            if (draftWall.Month != committedWall.Month) fields.Add("Month");
            if (draftWall.Year != committedWall.Year) fields.Add("Year");
            if (draftZoneId != committedZoneId) fields.Add("TimeZone");
            if (instantDiffers && fields.Count == 0) fields.Add("Time");
            fields.Sort(StringComparer.Ordinal);
            return fields;
        }

        public string GetChangedFieldsText()
        {
            return string.Join(",", GetChangedFields().ToArray());
        }

        public BallyClockCommitResult Commit(DateTime deviceUtcNow, long monotonicTicks,
            Func<BallyClockSetting, bool> persist)
        {
            BallyClockCommitResult result = new BallyClockCommitResult();
            if (!draftActive)
            {
                result.status = BallyClockCommitStatus.NoChange;
                result.message = "Set: no pending clock changes.";
                return result;
            }
            List<string> fields = GetChangedFields();
            if (fields.Count == 0)
            {
                ClearDraft();
                result.status = BallyClockCommitStatus.NoChange;
                result.message = "Set: no pending clock changes.";
                return result;
            }
            BallyClockSetting next = new BallyClockSetting(
                anchorUtcTicks - deviceUtcAtAnchorTicks, draftZoneId);
            bool persisted = false;
            string error = null;
            if (persist == null)
            {
                error = "persistence is unavailable";
            }
            else
            {
                try { persisted = persist(next.Clone()); }
                catch (Exception e) { error = e.Message; }
            }
            if (!persisted)
            {
                result.status = BallyClockCommitStatus.Failed;
                result.fields = fields;
                result.fieldsText = string.Join(",", fields.ToArray());
                result.message = "Clock and time zone were not saved" +
                    (string.IsNullOrEmpty(error) ? "." : ": " + error);
                return result;
            }
            committedSkewTicks = next.skewTicks;
            committedZoneId = next.zoneId;
            committedZone = catalog.Resolve(next.zoneId);
            ClearDraft();
            result.status = BallyClockCommitStatus.Saved;
            result.fields = fields;
            result.fieldsText = string.Join(",", fields.ToArray());
            result.setting = next.Clone();
            result.message = "Clock and time zone saved";
            return result;
        }

        public BallyClockDiscardResult DiscardDraft()
        {
            BallyClockDiscardResult result = new BallyClockDiscardResult();
            if (!draftActive) return result;
            result.hadDraft = true;
            result.fields = GetChangedFields();
            result.discardedChanges = result.fields.Count > 0;
            result.fieldsText = string.Join(",", result.fields.ToArray());
            ClearDraft();
            return result;
        }

        private void EnsureDraft(DateTime deviceUtcNow, long monotonicTicks)
        {
            if (draftActive) return;
            DateTime deviceUtc = BallyClockMath.AsUtc(deviceUtcNow);
            draftActive = true;
            anchorUtcTicks = BallyClockMath.AddClamped(deviceUtc.Ticks, committedSkewTicks);
            anchorMonotonicTicks = monotonicTicks;
            deviceUtcAtAnchorTicks = deviceUtc.Ticks;
            draftZoneId = committedZoneId;
        }

        private void AdvanceDraftToNow(DateTime deviceUtcNow, long monotonicTicks)
        {
            long elapsed = monotonicTicks > anchorMonotonicTicks
                ? monotonicTicks - anchorMonotonicTicks : 0L;
            anchorUtcTicks = BallyClockMath.AddClamped(anchorUtcTicks, elapsed);
            anchorMonotonicTicks = monotonicTicks;
            deviceUtcAtAnchorTicks = BallyClockMath.AsUtc(deviceUtcNow).Ticks;
        }

        private IBallyClockZone ResolveDraftZone()
        {
            IBallyClockZone zone = catalog.Resolve(draftZoneId);
            return zone ?? committedZone;
        }

        private void ClearDraft()
        {
            draftActive = false;
            anchorUtcTicks = 0;
            anchorMonotonicTicks = 0;
            deviceUtcAtAnchorTicks = 0;
            draftZoneId = null;
        }
    }
}
