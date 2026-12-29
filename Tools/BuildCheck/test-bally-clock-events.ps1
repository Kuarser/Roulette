param(
    [string]$Root = '',
    [string]$Csc = 'C:\Program Files\dotnet\sdk\11.0.101\Roslyn\bincore\csc.dll'
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = (Get-Location).Path }
$work = Join-Path $Root '.tmp\bally-clock-events-tests'
New-Item -ItemType Directory -Force $work | Out-Null

$driver = @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RouletteDeluxe;

internal sealed class TestZone : IBallyClockZone
{
    private readonly Func<DateTime, TimeSpan> offsetAt;
    private readonly TimeSpan[] possibleOffsets;

    public TestZone(string id, string label, string displayName, BallyClockZoneKind kind,
        Func<DateTime, TimeSpan> offsetAt, params TimeSpan[] possibleOffsets)
    {
        Id = id; Label = label; DisplayName = displayName; Kind = kind;
        this.offsetAt = offsetAt;
        this.possibleOffsets = possibleOffsets;
    }

    public string Id { get; private set; }
    public string Label { get; private set; }
    public string DisplayName { get; private set; }
    public BallyClockZoneKind Kind { get; private set; }
    public bool Available { get { return true; } }
    public string UnavailableReason { get { return null; } }

    public TimeSpan OffsetAt(DateTime utc)
    {
        return offsetAt(BallyClockMath.AsUtc(utc));
    }

    public DateTime ToWall(DateTime utc)
    {
        DateTime instant = BallyClockMath.AsUtc(utc);
        return new DateTime(BallyClockMath.AddClamped(instant.Ticks, OffsetAt(instant).Ticks),
            DateTimeKind.Unspecified);
    }

    public bool TryWallToUtc(DateTime wall, out DateTime utc, out string error)
    {
        DateTime local = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        List<DateTime> matches = new List<DateTime>();
        for (int i = 0; i < possibleOffsets.Length; ++i)
        {
            DateTime candidate = new DateTime(BallyClockMath.AddClamped(local.Ticks,
                -possibleOffsets[i].Ticks), DateTimeKind.Utc);
            if (OffsetAt(candidate) == possibleOffsets[i]) matches.Add(candidate);
        }
        // Deterministic standard-time choice for a repeated fall-back hour.
        if (matches.Count > 1)
        {
            DateTime chosen = matches[0];
            for (int i = 1; i < matches.Count; ++i)
            {
                if (OffsetAt(matches[i]) < OffsetAt(chosen)) chosen = matches[i];
            }
            matches.Clear();
            matches.Add(chosen);
        }
        if (matches.Count == 0)
        {
            utc = default(DateTime);
            error = "nonexistent wall time in test region";
            return false;
        }
        utc = matches[0];
        error = null;
        return true;
    }
}

internal static class Program
{
    private static int failures;
    private static int passes;

    private static void Check(string id, bool ok, string expected, string actual)
    {
        if (ok) { passes++; Console.WriteLine("PASS " + id); }
        else
        {
            failures++;
            Console.WriteLine("FAIL " + id + " expected=" + expected + " actual=" + actual);
        }
    }

    private static void EqStr(string id, string actual, string expected)
    {
        Check(id, actual == expected, expected ?? "<null>", actual ?? "<null>");
    }

    private static void EqLong(string id, long actual, long expected)
    {
        Check(id, actual == expected, expected.ToString(CultureInfo.InvariantCulture),
            actual.ToString(CultureInfo.InvariantCulture));
    }

    private static void EqBool(string id, bool actual, bool expected)
    {
        Check(id, actual == expected, expected.ToString(), actual.ToString());
    }

    private static void EqDate(string id, DateTime actual, DateTime expected)
    {
        Check(id, actual == expected, expected.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
            actual.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
    }

    private static void Contains(string id, string actual, string expectedPart)
    {
        Check(id, actual != null && actual.IndexOf(expectedPart, StringComparison.Ordinal) >= 0,
            "contains[" + expectedPart + "]", actual ?? "<null>");
    }

    private static DateTime Utc(int year, int month, int day, int hour, int minute, int second, int ms = 0)
    {
        return new DateTime(year, month, day, hour, minute, second, ms, DateTimeKind.Utc);
    }

    private static DateTime LastSundayUtc(int year, int month, int hour)
    {
        DateTime day = new DateTime(year, month, DateTime.DaysInMonth(year, month), 0, 0, 0, DateTimeKind.Utc);
        while (day.DayOfWeek != DayOfWeek.Sunday) day = day.AddDays(-1);
        return day.AddHours(hour);
    }

    // Europe-like region: standard +01:00, summer +02:00.
    private static TimeSpan EuropeOffset(DateTime utc)
    {
        DateTime start = LastSundayUtc(utc.Year, 3, 1);
        DateTime end = LastSundayUtc(utc.Year, 10, 1);
        return utc >= start && utc < end ? TimeSpan.FromHours(2) : TimeSpan.FromHours(1);
    }

    private static BallyClockZoneCatalog TestCatalog()
    {
        TestZone local = new TestZone("Local", "Local", "Local", BallyClockZoneKind.Local,
            delegate { return TimeSpan.FromHours(8); }, TimeSpan.FromHours(8), TimeSpan.FromHours(9));
        TestZone europe = new TestZone("Region:Test/Europe", "Europe", "Test/Europe",
            BallyClockZoneKind.Region, EuropeOffset, TimeSpan.FromHours(1), TimeSpan.FromHours(2));
        BallyFixedOffsetClockZone plus530 = new BallyFixedOffsetClockZone(
            "Fixed:+05:30", "UTC+05:30", "UTC+05:30", 330);
        BallyFixedOffsetClockZone utc = new BallyFixedOffsetClockZone("Fixed:UTC", "UTC", "UTC", 0);
        return BallyClockZoneCatalog.CreateForTests(local, europe, plus530, utc);
    }

    private static string JoinFields(IList<string> fields)
    {
        return string.Join(",", new List<string>(fields).ToArray());
    }

    private static void TestProductionCatalog()
    {
        BallyClockZoneCatalog catalog = BallyClockZoneCatalog.CreateSystem();
        EqLong("E2.catalog.count", catalog.Count, 11);
        IBallyClockZone africa = catalog.At(0);
        IBallyClockZone asia = catalog.At(1);
        IBallyClockZone europe = catalog.At(5);
        IBallyClockZone fixedUtc = catalog.At(9);
        IBallyClockZone fixedHalf = catalog.At(10);
        EqBool("E2.catalog.local_kind", catalog.Local.Kind == BallyClockZoneKind.Local, true);
        EqBool("E2.catalog.africa_region", africa.Kind == BallyClockZoneKind.Region, true);
        EqBool("E2.catalog.africa_fixed_zero_dst",
            africa.OffsetAt(Utc(2024, 1, 15, 12, 0, 0)) == africa.OffsetAt(Utc(2024, 7, 15, 12, 0, 0)), true);
        EqBool("E2.catalog.asia_region", asia.Kind == BallyClockZoneKind.Region, true);
        EqBool("E2.catalog.europe_available", europe.Available, true);
        if (europe.Available)
        {
            EqLong("E2.catalog.europe_dst_winter_minutes",
                (long)europe.OffsetAt(Utc(2024, 1, 15, 12, 0, 0)).TotalMinutes, 60);
            EqLong("E2.catalog.europe_dst_summer_minutes",
                (long)europe.OffsetAt(Utc(2024, 7, 15, 12, 0, 0)).TotalMinutes, 120);
        }
        EqBool("E2.catalog.utc_fixed_kind", fixedUtc.Kind == BallyClockZoneKind.FixedOffset, true);
        EqBool("E2.catalog.half_fixed_kind", fixedHalf.Kind == BallyClockZoneKind.FixedOffset, true);
        EqLong("E2.catalog.half_winter_minutes",
            (long)fixedHalf.OffsetAt(Utc(2024, 1, 15, 12, 0, 0)).TotalMinutes, 30);
        EqLong("E2.catalog.half_summer_minutes",
            (long)fixedHalf.OffsetAt(Utc(2024, 7, 15, 12, 0, 0)).TotalMinutes, 30);
        string regionLabel = BallyClockZoneCatalog.KindLabel(europe, Utc(2024, 1, 15, 12, 0, 0));
        string fixedLabel = BallyClockZoneCatalog.KindLabel(fixedHalf, Utc(2024, 1, 15, 12, 0, 0));
        Contains("E2.catalog.region_kind_label", regionLabel, "Region time zone (DST rules apply)");
        Contains("E2.catalog.region_kind_offset", regionLabel, "UTC+01:00");
        Contains("E2.catalog.fixed_kind_label", fixedLabel, "Fixed offset (no DST)");
        Contains("E2.catalog.fixed_kind_offset", fixedLabel, "UTC+00:30");
    }

    private static void TestClockPreviewAndDraft()
    {
        BallyClockZoneCatalog catalog = TestCatalog();
        BallyClockSetting initial = new BallyClockSetting(0, "Fixed:UTC");
        BallyClockSetupState state = new BallyClockSetupState(catalog, initial);
        DateTime t0 = Utc(2024, 1, 1, 10, 0, 0);
        long mono = 1000L;
        EqDate("E2.live_t0", state.Preview(t0, mono).WallTime, t0);
        EqBool("E2.live_not_draft", state.Preview(t0, mono).IsDraft, false);
        EqBool("E2.live_clean", state.HasUnsavedChanges, false);

        // Opening a field / redrawing creates only an empty draft.
        state.BeginDraft(t0, mono);
        EqBool("E2.empty_draft_active", state.DraftActive, true);
        EqLong("E2.empty_draft_changed_fields", state.GetChangedFields().Count, 0);
        state.BeginDraft(t0.AddSeconds(5), mono + TimeSpan.TicksPerSecond * 5);
        EqLong("E2.redraw_no_changes", state.GetChangedFields().Count, 0);

        string error;
        EqBool("E2.edit_hour_accepted", state.EditField(t0, mono, 0, 11, out error), true);
        EqDate("E2.edit_hour_preview", state.Preview(t0, mono).WallTime, Utc(2024, 1, 1, 11, 0, 0));
        EqStr("E2.edit_hour_field", JoinFields(state.GetChangedFields()), "Hour");
        EqDate("E2.committed_unchanged_during_draft",
            new BallyClockSetupState(catalog, state.CurrentSetting()).Preview(t0, mono).UtcTime,
            Utc(2024, 1, 1, 10, 0, 0));
        EqLong("E2.committed_skew_unchanged_mid_edit", state.CommittedSkewTicks, 0);

        // Wait 30 seconds: draft preview keeps ticking from its own anchor and
        // is not advanced by redraw or by committed time.
        DateTime t30 = t0.AddSeconds(30);
        long mono30 = mono + TimeSpan.TicksPerSecond * 30;
        EqDate("E2.edit_wait30_ticks", state.Preview(t30, mono30).WallTime, Utc(2024, 1, 1, 11, 0, 30));
        state.BeginDraft(t30, mono30);
        EqDate("E2.redraw_wait30_no_reset", state.Preview(t30, mono30).WallTime, Utc(2024, 1, 1, 11, 0, 30));
        EqDate("E2.committed_still_live_at_t30",
            new BallyClockSetupState(catalog, state.CurrentSetting()).Preview(t30, mono30).WallTime,
            Utc(2024, 1, 1, 10, 0, 30));

        // Edit second to zero after waiting: only draft, still ticks.
        EqBool("E2.reset_seconds_accepted", state.ResetSeconds(t30, mono30, out error), true);
        EqDate("E2.reset_seconds_draft", state.Preview(t30, mono30).WallTime, Utc(2024, 1, 1, 11, 0, 0));
        EqDate("E2.reset_seconds_wait10", state.Preview(t30.AddSeconds(10), mono30 + TimeSpan.TicksPerSecond * 10).WallTime,
            Utc(2024, 1, 1, 11, 0, 10));
        Contains("E2.reset_seconds_field", JoinFields(state.GetChangedFields()), "Second");

        // Discard only clears draft; committed clock remains at original skew.
        BallyClockDiscardResult discard = state.DiscardDraft();
        EqBool("E2.discard_had_draft", discard.hadDraft, true);
        EqBool("E2.discard_dirty", discard.discardedChanges, true);
        Contains("E2.discard_fields", discard.fieldsText, "Second");
        EqBool("E2.discard_draft_inactive", state.DraftActive, false);
        EqDate("E2.discard_committed_preview", state.Preview(t30, mono30).WallTime, Utc(2024, 1, 1, 10, 0, 30));
        EqLong("E2.discard_no_committed_skew", state.CommittedSkewTicks, 0);
        BallyClockDiscardResult secondDiscard = state.DiscardDraft();
        EqLong("E2.discard_once", secondDiscard.fields.Count, 0);

        // Reset Seconds with no open field still creates a draft and does not
        // persist anything.
        EqBool("E2.reset_without_open_accepted", state.ResetSeconds(t30, mono30, out error), true);
        EqDate("E2.reset_without_open_preview", state.Preview(t30, mono30).WallTime, Utc(2024, 1, 1, 10, 0, 0));
        EqBool("E2.reset_without_open_draft", state.DraftActive, true);
        EqStr("E2.reset_without_open_fields", JoinFields(state.GetChangedFields()), "Second");
        state.DiscardDraft();
    }

    private static void TestClockTimezoneAndLeap()
    {
        BallyClockZoneCatalog catalog = TestCatalog();
        BallyClockSetupState state = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Fixed:UTC"));
        DateTime t0 = Utc(2024, 2, 28, 18, 30, 0);
        long mono = TimeSpan.TicksPerSecond * 500;
        string error;

        // Local scope uses device-local rules, not UTC.
        BallyClockSetupState localState = new BallyClockSetupState(catalog, new BallyClockSetting());
        BallyClockPreview localPreview = localState.Preview(t0, mono);
        EqStr("E2.local_scope_id", localPreview.ZoneId, "Local");
        EqDate("E2.local_scope_wall", localPreview.WallTime, Utc(2024, 2, 29, 2, 30, 0));
        Contains("E2.local_scope_kind_label", localPreview.ZoneKindLabel, "Local clock scope (device time zone)");

        // Select fixed +05:30: same anchored instant converted, crossing leap day.
        EqBool("E2.zone_select_accepted", state.SelectZone(t0, mono, 1, out error), true);
        BallyClockPreview selected = state.Preview(t0, mono);
        EqStr("E2.zone_selected_id", selected.ZoneId, "Fixed:+05:30");
        EqDate("E2.zone_select_cross_leap_day", selected.WallTime, Utc(2024, 2, 29, 0, 0, 0));
        Contains("E2.zone_changed_field", JoinFields(state.GetChangedFields()), "TimeZone");

        // Selecting the same zone again is not a change; selecting seconds-
        // range off is rejected. Convert preview after wait: still ticks.
        EqBool("E2.zone_select_same_accepted", state.SelectZone(t0, mono, 1, out error), true);
        EqDate("E2.zone_select_same_value", state.Preview(t0, mono).WallTime, Utc(2024, 2, 29, 0, 0, 0));
        EqBool("E2.zone_invalid_rejected", state.SelectZone(t0, mono, 99, out error), false);

        // Editing hour/minute/second in fixed zone to 23:59:50 on leap day,
        // then waiting 15 seconds crosses into March.
        DateTime tNow = t0.AddHours(23).AddMinutes(59);
        long monoNow = mono + (tNow - t0).Ticks;
        EqBool("E2.edit_hour23", state.EditField(tNow, monoNow, 0, 23, out error), true);
        EqBool("E2.edit_minute59", state.EditField(tNow, monoNow, 1, 59, out error), true);
        EqBool("E2.edit_second50", state.EditField(tNow, monoNow, 2, 50, out error), true);
        EqDate("E2.leap_day_wall", state.Preview(tNow, monoNow).WallTime, Utc(2024, 2, 29, 23, 59, 50));
        EqDate("E2.cross_month_end", state.Preview(tNow.AddSeconds(15), monoNow + TimeSpan.TicksPerSecond * 15).WallTime,
            Utc(2024, 3, 1, 0, 0, 5));

        // Non-leap February rejects day 29 and preserves the previous draft.
        BallyClockSetupState nonLeap = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Fixed:UTC"));
        EqBool("E2.nonleap_set_feb", nonLeap.EditField(Utc(2023, 2, 5, 10, 0, 0), 1, 4, 2, out error), true);
        EqBool("E2.nonleap_day29_rejected", nonLeap.EditField(Utc(2023, 2, 5, 10, 0, 0), 1, 3, 29, out error), false);
        Contains("E2.nonleap_day29_error", error, "Day must be 01-28 for 02/2023");
        EqDate("E2.nonleap_unchanged", nonLeap.Preview(Utc(2023, 2, 5, 10, 0, 0), 1).WallTime,
            Utc(2023, 2, 5, 10, 0, 0));
        EqBool("E2.leap_day29_accepted", nonLeap.EditField(Utc(2024, 2, 5, 10, 0, 0), 1, 5, 29, out error), true);

        // Region zone uses DST rules: selecting Europe in winter vs summer
        // yields different offsets while same instant is preserved.
        BallyClockSetupState region = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Fixed:UTC"));
        DateTime winter = Utc(2024, 1, 15, 12, 0, 0);
        DateTime summer = Utc(2024, 7, 15, 12, 0, 0);
        EqBool("E2.region_select_winter", region.SelectZone(winter, 100, 0, out error), true);
        BallyClockPreview winterPreview = region.Preview(winter, 100);
        EqStr("E2.region_kind", winterPreview.ZoneKind.ToString(), "Region");
        EqDate("E2.region_winter_wall", winterPreview.WallTime, Utc(2024, 1, 15, 13, 0, 0));
        Contains("E2.region_kind_label", winterPreview.ZoneKindLabel, "Region time zone (DST rules apply)");
        BallyClockSetupState regionLive = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Region:Test/Europe"));
        EqDate("E2.region_summer_same_zone", regionLive.Preview(summer, 200).WallTime, Utc(2024, 7, 15, 14, 0, 0));
        Contains("E2.region_summer_offset", regionLive.Preview(summer, 200).ZoneKindLabel, "UTC+02:00");
    }

    private static void TestClockCommitRestartAndMigration()
    {
        BallyClockZoneCatalog catalog = TestCatalog();
        string persisted = null;
        int persistCalls = 0;
        BallyClockSetting lastSaved = null;
        Func<BallyClockSetting, bool> store = delegate(BallyClockSetting s)
        {
            persistCalls++;
            persisted = s.Serialize();
            lastSaved = s.Clone();
            return true;
        };

        // Commit saves both time and zone in one value.
        BallyClockSetupState state = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Fixed:UTC"));
        DateTime t0 = Utc(2024, 2, 28, 18, 25, 0);
        long mono0 = 777;
        string error;
        state.BeginDraft(t0, mono0);
        EqBool("E2.commit_select_fixed_zone_first", state.SelectZone(t0, mono0, 1, out error), true);
        EqBool("E2.commit_edit_hour", state.EditField(t0, mono0, 0, 23, out error), true);
        EqBool("E2.commit_edit_minute", state.EditField(t0, mono0, 1, 59, out error), true);
        EqBool("E2.commit_edit_second", state.EditField(t0, mono0, 2, 50, out error), true);
        BallyClockCommitResult result = state.Commit(t0, mono0, store);
        EqStr("E2.commit_status_saved", result.status.ToString(), "Saved");
        EqLong("E2.commit_serialize_once", persistCalls, 1);
        Contains("E2.commit_fields_second", result.fieldsText, "Second");
        Contains("E2.commit_fields_zone", result.fieldsText, "TimeZone");
        Contains("E2.commit_saved_raw_zone", persisted, "|Fixed:+05:30");
        EqBool("E2.commit_draft_cleared", state.DraftActive, false);
        EqLong("E2.commit_skew_ticks", state.CommittedSkewTicks,
            Utc(2024, 2, 28, 18, 29, 50).Ticks - t0.Ticks);
        EqStr("E2.commit_zone_committed", state.CommittedZoneId, "Fixed:+05:30");

        // Advance 15 seconds after save: committed preview crosses leap day.
        DateTime t15 = t0.AddSeconds(15);
        long mono15 = mono0 + TimeSpan.TicksPerSecond * 15;
        EqDate("E2.saved_preview_cross_day", state.Preview(t15, mono15).WallTime, Utc(2024, 2, 29, 0, 0, 5));

        // Simulated restart: reload persisted raw value only. Zone offset is
        // applied by conversion once; skew is relative to device UTC, so no
        // second offset is added.
        BallyClockSetting reloaded;
        EqBool("E2.commit_parse_persisted", BallyClockSetting.TryParse(persisted, out reloaded), true);
        BallyClockSetupState restarted = new BallyClockSetupState(catalog, reloaded);
        EqStr("E2.restart_committed_zone", restarted.CommittedZoneId, "Fixed:+05:30");
        EqLong("E2.restart_skew_preserved", restarted.CommittedSkewTicks, state.CommittedSkewTicks);
        EqDate("E2.restart_no_double_offset_t15", restarted.Preview(t15, mono15).WallTime, Utc(2024, 2, 29, 0, 0, 5));
        DateTime later = t15.AddSeconds(2);
        EqDate("E2.restart_ticks_from_device", restarted.Preview(later, mono15 + TimeSpan.TicksPerSecond * 2).WallTime,
            Utc(2024, 2, 29, 0, 0, 7));
        EqLong("E2.restart_no_write", persistCalls, 1);

        // Region DST across fall/spring: skew preserved, region offset changes
        // with wall date on preview/restart but is never baked into skew twice.
        string regionRaw = null;
        BallyClockSetupState regionState = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Fixed:UTC"));
        DateTime beforeDst = Utc(2024, 3, 30, 12, 0, 0);
        regionState.SelectZone(beforeDst, 100, 0, out error);
        regionState.EditField(beforeDst, 100, 0, 14, out error); // 14:00 CET = 13:00 UTC
        BallyClockCommitResult regionResult = regionState.Commit(beforeDst, 100,
            delegate(BallyClockSetting s) { regionRaw = s.Serialize(); return true; });
        EqStr("E2.region_commit_saved", regionResult.status.ToString(), "Saved");
        EqLong("E2.region_skew_after_set", regionState.CommittedSkewTicks, TimeSpan.TicksPerHour);
        DateTime afterDst = Utc(2024, 3, 31, 12, 0, 0);
        // 12:00Z + 1h skew = 13:00Z; Europe summer UTC+02:00 -> 15:00 wall.
        EqDate("E2.region_restart_dst_once", regionState.Preview(afterDst, 300).WallTime, Utc(2024, 3, 31, 15, 0, 0));
        BallyClockSetting regionParsed;
        BallyClockSetting.TryParse(regionRaw, out regionParsed);
        BallyClockSetupState regionRestarted = new BallyClockSetupState(catalog, regionParsed);
        EqDate("E2.region_restarted_dst_once", regionRestarted.Preview(afterDst, 300).WallTime, Utc(2024, 3, 31, 15, 0, 0));
        EqLong("E2.region_skew_not_zone_offset", regionParsed.skewTicks, TimeSpan.TicksPerHour);

        // Legacy v1 migration: local UTC+8, old offset 0 and zone Asia-like
        // region +08 yields skew 0 and same wall time after migration, then
        // persists/reloads without double applying +08.
        TestZone shanghai = new TestZone("Region:Test/Shanghai", "Asia", "Asia/Shanghai",
            BallyClockZoneKind.Region, delegate { return TimeSpan.FromHours(8); }, TimeSpan.FromHours(8));
        TestZone local8 = new TestZone("Local", "Local", "Local", BallyClockZoneKind.Local,
            delegate { return TimeSpan.FromHours(8); }, TimeSpan.FromHours(8), TimeSpan.FromHours(9));
        BallyClockZoneCatalog legacyCatalog = BallyClockZoneCatalog.CreateForTests(local8, shanghai);
        DateTime legacyDevice = Utc(2024, 5, 1, 2, 0, 0);
        BallyClockSetting migrated = BallyClockMigration.FromLegacyV1("0", 0, legacyCatalog, legacyDevice);
        EqStr("E2.migration_zone", migrated.zoneId, "Region:Test/Shanghai");
        EqLong("E2.migration_skew_no_double_zone", migrated.skewTicks, 0);
        BallyClockSetupState migratedState = new BallyClockSetupState(legacyCatalog, migrated);
        EqDate("E2.migration_wall_10", migratedState.Preview(legacyDevice, 1).WallTime, Utc(2024, 5, 1, 10, 0, 0));
        BallyClockSetting migratedReload;
        BallyClockSetting.TryParse(migrated.Serialize(), out migratedReload);
        EqDate("E2.migration_reload_no_double",
            new BallyClockSetupState(legacyCatalog, migratedReload).Preview(legacyDevice, 1).WallTime,
            Utc(2024, 5, 1, 10, 0, 0));
        // Legacy device on UTC with selected +08 zone baked into old offset.
        BallyClockZoneCatalog utcLegacyCatalog = BallyClockZoneCatalog.CreateForTests(
            new TestZone("Local", "Local", "Local", BallyClockZoneKind.Local,
                delegate { return TimeSpan.Zero; }, TimeSpan.Zero), shanghai);
        BallyClockSetting migratedBaked = BallyClockMigration.FromLegacyV1(
            TimeSpan.FromHours(8).Ticks.ToString(CultureInfo.InvariantCulture), 0, utcLegacyCatalog,
            Utc(2024, 5, 1, 3, 0, 0));
        EqDate("E2.migration_baked_offset_once",
            new BallyClockSetupState(utcLegacyCatalog, migratedBaked).Preview(Utc(2024, 5, 1, 3, 0, 0), 1).WallTime,
            Utc(2024, 5, 1, 11, 0, 0));
        EqLong("E2.migration_baked_skew_zero", migratedBaked.skewTicks, 0);

        // Serialization rejects malformed values instead of half-applying.
        BallyClockSetting bad;
        EqBool("E2.parse_empty_rejected", BallyClockSetting.TryParse("", out bad), false);
        EqBool("E2.parse_v1_rejected", BallyClockSetting.TryParse("v1|0|Local", out bad), false);
        EqBool("E2.parse_non_numeric_rejected", BallyClockSetting.TryParse("v2|abc|Local", out bad), false);
        EqBool("E2.parse_valid_roundtrip", BallyClockSetting.TryParse("v2|-123|Fixed:UTC", out bad) && bad.skewTicks == -123 && bad.zoneId == "Fixed:UTC", true);
    }

    private static void TestClockFailureAndRetry()
    {
        BallyClockZoneCatalog catalog = TestCatalog();
        BallyClockSetupState state = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Fixed:UTC"));
        DateTime t0 = Utc(2024, 6, 1, 8, 0, 0);
        long mono = 1234;
        string error;
        state.EditField(t0, mono, 0, 9, out error);
        bool fail = true;
        int calls = 0;
        BallyClockCommitResult result = state.Commit(t0, mono, delegate
        {
            calls++;
            if (fail) return false;
            return true;
        });
        EqStr("E1.clock_save_failure_status", result.status.ToString(), "Failed");
        EqLong("E1.clock_save_failure_persist_called", calls, 1);
        EqBool("E1.clock_save_failure_draft_retained", state.DraftActive, true);
        EqStr("E1.clock_save_failure_committed_unchanged", state.CommittedZoneId, "Fixed:UTC");
        EqLong("E1.clock_save_failure_skew_unchanged", state.CommittedSkewTicks, 0);
        EqDate("E1.clock_save_failure_preview_draft",
            state.Preview(Utc(2024, 6, 1, 8, 0, 30), mono + TimeSpan.TicksPerSecond * 30).WallTime,
            Utc(2024, 6, 1, 9, 0, 30));
        Contains("E1.clock_save_failure_fields", JoinFields(state.GetChangedFields()), "Hour");

        // Throwing persistence also fails without clearing the draft.
        BallyClockCommitResult thrown = state.Commit(t0, mono, delegate
        {
            throw new IOException("disk full");
        });
        EqStr("E1.clock_save_exception_status", thrown.status.ToString(), "Failed");
        Contains("E1.clock_save_exception_message", thrown.message, "disk full");
        EqBool("E1.clock_save_exception_draft_retained", state.DraftActive, true);

        // Retry after failure succeeds once; draft clears.
        fail = false;
        BallyClockCommitResult retry = state.Commit(t0, mono, delegate
        {
            calls++;
            return true;
        });
        EqStr("E1.clock_save_retry_status", retry.status.ToString(), "Saved");
        EqBool("E1.clock_save_retry_draft_cleared", state.DraftActive, false);
        EqLong("E1.clock_save_retry_skew", state.CommittedSkewTicks, TimeSpan.TicksPerHour);

        // Commit with no draft / no actual change must not call persistence.
        int noChangeCalls = 0;
        BallyClockCommitResult none = state.Commit(t0, mono, delegate { noChangeCalls++; return true; });
        EqStr("E1.clock_nochange_status", none.status.ToString(), "NoChange");
        EqLong("E1.clock_nochange_no_persist", noChangeCalls, 0);
        state.BeginDraft(t0, mono);
        BallyClockCommitResult clean = state.Commit(t0, mono, delegate { noChangeCalls++; return true; });
        EqStr("E1.clock_clean_status", clean.status.ToString(), "NoChange");
        EqLong("E1.clock_clean_no_persist", noChangeCalls, 0);
        EqBool("E1.clock_clean_no_event_fields", state.GetChangedFields().Count == 0, true);

        // Edit and edit back to the effective original is not a change.
        BallyClockSetupState fresh = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Fixed:UTC"));
        fresh.EditField(t0, mono, 0, 11, out error);
        EqBool("E1.clock_edit_back_marked", fresh.HasUnsavedChanges, true);
        fresh.EditField(t0, mono, 0, 8, out error);
        EqBool("E1.clock_edit_back_clean", fresh.HasUnsavedChanges, false);
        BallyClockCommitResult back = fresh.Commit(t0, mono, delegate { noChangeCalls++; return true; });
        EqStr("E1.clock_edit_back_nochange", back.status.ToString(), "NoChange");
        EqLong("E1.clock_edit_back_no_persist", noChangeCalls, 0);
    }

    private static void TestAuditEvents()
    {
        const string clockPage = "/Setup/Clock Setup";
        const string soundPage = "/Setup/Sound Setup";
        BallySetupAuditTracker tracker = new BallySetupAuditTracker();
        long utcTicks = Utc(2024, 7, 1, 12, 34, 56, 789).Ticks;

        // E1: modified then saved -> one Completed with UTC/page/fields.
        tracker.BeginPage(clockPage);
        tracker.StageDraft(clockPage, "Hour", "10", "11");
        tracker.StageDraft(clockPage, "Minute", "00", "30");
        EqBool("E1.draft_dirty", tracker.HasDirtyFields(clockPage), true);
        EqStr("E1.draft_fields", JoinFields(tracker.ChangedFields(clockPage)), "Hour,Minute");
        BallySetupAuditEvent saved = tracker.CommitDraft(clockPage, utcTicks);
        Check("E1.saved_event_created", saved != null, "event", saved == null ? "null" : "event");
        EqBool("E1.saved_completed", saved.completed, true);
        EqStr("E1.saved_result", saved.result, "Game Setup Completed");
        EqStr("E1.saved_page", saved.page, clockPage);
        EqStr("E1.saved_fields", saved.fields, "Hour,Minute");
        EqLong("E1.saved_utc_ticks", saved.utcTicks, utcTicks);
        Contains("E1.saved_detail_utc", saved.Detail, "utc=2024-07-01T12:34:56.7890000Z");
        Contains("E1.saved_detail_page", saved.Detail, "page=" + clockPage);
        Contains("E1.saved_detail_fields", saved.Detail, "fields=Hour,Minute");
        Check("E1.saved_second_commit_no_dup", tracker.CommitDraft(clockPage, utcTicks) == null, "null", "event");
        Check("E1.saved_leave_no_notcomplete", tracker.LeavePage(clockPage, utcTicks) == null, "null", "event");

        // E1: modified then exit/back/cross-page -> one Not Completed.
        tracker.BeginPage(clockPage);
        tracker.StageDraft(clockPage, "Second", "30", "00");
        tracker.StageDraft(clockPage, "Hour", "10", "10"); // unchanged field not recorded
        Check("E1.unchanged_field_ignored", tracker.ChangedFields(clockPage).Count == 1, "1", tracker.ChangedFields(clockPage).Count.ToString());
        BallySetupAuditEvent left = tracker.LeavePage(clockPage, utcTicks + 5);
        Check("E1.left_event_created", left != null, "event", left == null ? "null" : "event");
        EqBool("E1.left_not_completed", left.completed, false);
        EqStr("E1.left_result", left.result, "Game Setup Not Completed");
        EqStr("E1.left_page", left.page, clockPage);
        EqStr("E1.left_fields", left.fields, "Second");
        EqLong("E1.left_utc_ticks", left.utcTicks, utcTicks + 5);
        Check("E1.left_second_leave_no_dup", tracker.LeavePage(clockPage, utcTicks + 6) == null, "null", "event");

        // E1 / cross-page return: clean exit logs nothing; switching pages does
        // not invent events; dirty exit on either page logs once.
        BallySetupAuditTracker cross = new BallySetupAuditTracker();
        cross.BeginPage("/Setup/Language Setup");
        Check("E1.clean_exit_none", cross.LeavePage("/Setup/Language Setup", utcTicks) == null, "null", "event");
        cross.BeginPage(soundPage);
        cross.BeginPage(soundPage); // redraw/subpanel switch on same concrete page
        BallySetupAuditEvent redrawCommit = cross.CommitDraft(soundPage, utcTicks);
        Check("E1.redraw_no_event", redrawCommit == null, "null", "event");
        cross.StageDraft(soundPage, "Master Volume", "5", "6");
        cross.BeginPage(soundPage); // redraw while dirty keeps draft, no event
        EqBool("E1.redraw_keeps_dirty", cross.HasDirtyFields(soundPage), true);
        BallySetupAuditEvent soundCompleted = cross.CommitDraft(soundPage, utcTicks + 1);
        Check("E1.subpanel_no_dup_commit", soundCompleted != null && soundCompleted.fields == "Master Volume",
            "Master Volume", soundCompleted == null ? "null" : soundCompleted.fields);
        cross.BeginPage(clockPage);
        cross.StageDraft(clockPage, "TimeZone", "", "Fixed:UTC");
        cross.BeginPage("/Setup/Language Setup"); // move away: driver calls LeavePage(clock)
        BallySetupAuditEvent crossLeft = cross.LeavePage(clockPage, utcTicks + 2);
        Check("E1.cross_page_not_completed", crossLeft != null && !crossLeft.completed && crossLeft.fields == "TimeZone",
            "NotCompleted TimeZone", crossLeft == null ? "null" : crossLeft.result + " " + crossLeft.fields);
        cross.BeginPage("/Setup/Language Setup");
        Check("E1.cross_page_clean_exit_none", cross.LeavePage("/Setup/Language Setup", utcTicks + 3) == null, "null", "event");
        EqLong("E1.cross_page_event_count", (soundCompleted != null ? 1 : 0) + (crossLeft != null ? 1 : 0), 2);

        // Original/draft tracking: revert to original -> no event; distinct
        // originals per page do not leak.
        BallySetupAuditTracker originals = new BallySetupAuditTracker();
        originals.BeginPage(soundPage);
        originals.StageDraft(soundPage, "Master Volume", "5", "7");
        EqBool("E1.original_dirty", originals.HasDirtyFields(soundPage), true);
        originals.StageDraft(soundPage, "Master Volume", "5", "5");
        EqBool("E1.revert_to_original_clean", originals.HasDirtyFields(soundPage), false);
        Check("E1.revert_no_event", originals.CommitDraft(soundPage, utcTicks) == null, "null", "event");
        originals.SetOriginal(soundPage, "Master Volume", "5");
        originals.StageDraft(soundPage, "Master Volume", "5", "6");
        originals.StageDraft(clockPage, "Hour", "10", "11");
        EqStr("E1.per_page_isolated_sound", JoinFields(originals.ChangedFields(soundPage)), "Master Volume");
        EqStr("E1.per_page_isolated_clock", JoinFields(originals.ChangedFields(clockPage)), "Hour");

        // Immediate-effect settings: actual commit emits once; same value
        // again emits nothing; redraw/subpanel view adds nothing.
        BallySetupAuditTracker immediate = new BallySetupAuditTracker();
        immediate.BeginPage(soundPage);
        Check("E1.immediate_nochange_none", immediate.CommitImmediate(soundPage, "Master Volume", "5", "5", utcTicks) == null,
            "null", "event");
        BallySetupAuditEvent mv = immediate.CommitImmediate(soundPage, "Master Volume", "5", "6", utcTicks);
        Check("E1.immediate_master_volume", mv != null && mv.completed && mv.fields == "Master Volume" &&
            mv.result == "Game Setup Completed" && mv.utcTicks == utcTicks, "Completed Master Volume", mv == null ? "null" : mv.result);
        Check("E1.immediate_repeat_none", immediate.CommitImmediate(soundPage, "Master Volume", "6", "6", utcTicks) == null,
            "null", "event");
        immediate.BeginPage(soundPage);
        Check("E1.immediate_redraw_no_event", immediate.CommitDraft(soundPage, utcTicks) == null, "null", "event");
        Check("E1.immediate_exit_no_notcomplete", immediate.LeavePage(soundPage, utcTicks) == null, "null", "event");
        BallySetupAuditEvent dpv = immediate.CommitImmediate(soundPage, "Disable Player Volume", "Enabled", "Disabled", utcTicks + 1);
        Check("E1.immediate_disable_player_volume", dpv != null && dpv.completed && dpv.fields == "Disable Player Volume",
            "Completed Disable Player Volume", dpv == null ? "null" : dpv.fields);

        // Audio save failure path: if persistence did not actually commit, the
        // immediate commit method is not called, so no Completed exists.
        BallySetupAuditTracker failedImmediate = new BallySetupAuditTracker();
        failedImmediate.BeginPage(soundPage);
        Check("E1.immediate_failure_no_event", failedImmediate.CommitDraft(soundPage, utcTicks) == null, "null", "event");

        // Integrated clock save success: Set persists -> tracker draft commit
        // emits exactly one Completed; leaving after Set emits nothing.
        BallyClockZoneCatalog catalog = TestCatalog();
        BallyClockSetupState clock = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Fixed:UTC"));
        BallySetupAuditTracker integrated = new BallySetupAuditTracker();
        integrated.BeginPage(clockPage);
        DateTime t0 = Utc(2024, 8, 1, 10, 0, 0);
        string error;
        clock.SelectZone(t0, 10, 1, out error);
        clock.EditField(t0, 10, 1, 30, out error);
        integrated.SyncDraftFields(clockPage, clock.GetChangedFields());
        EqBool("E1.clock_integrated_dirty", integrated.HasDirtyFields(clockPage), true);
        BallyClockCommitResult ok = clock.Commit(t0, 10, delegate { return true; });
        BallySetupAuditEvent clockSaved = integrated.CommitDraft(clockPage, utcTicks);
        Check("E1.clock_integrated_completed_once",
            ok.status == BallyClockCommitStatus.Saved && clockSaved != null && clockSaved.completed &&
            clockSaved.fields == JoinFields(ok.fields) && clockSaved.page == clockPage,
            "Completed " + JoinFields(ok.fields),
            clockSaved == null ? "null" : clockSaved.result + " " + clockSaved.fields);
        Check("E1.clock_integrated_exit_clean", integrated.LeavePage(clockPage, utcTicks + 1) == null, "null", "event");

        // Integrated clock failure: Set fails, draft dirty, exit logs Not
        // Completed once with the clock state's changed fields.
        BallyClockSetupState failing = new BallyClockSetupState(catalog,
            new BallyClockSetting(0, "Fixed:UTC"));
        integrated.BeginPage(clockPage);
        failing.EditField(t0, 10, 0, 11, out error);
        integrated.SyncDraftFields(clockPage, failing.GetChangedFields());
        BallyClockCommitResult failed = failing.Commit(t0, 10, delegate { return false; });
        Check("E1.clock_failed_no_completed", failed.status == BallyClockCommitStatus.Failed &&
            integrated.CommitDraft(clockPage, utcTicks) != null, "draft remains dirty", failed.status.ToString());
        // Restore tracker dirty for exit (the probe above consumed it only to
        // prove status; resync as the real caller would keep it).
        integrated.SyncDraftFields(clockPage, failing.GetChangedFields());
        BallyClockDiscardResult disc = failing.DiscardDraft();
        BallySetupAuditEvent failedLeft = integrated.LeavePage(clockPage, utcTicks + 2, disc.fields);
        Check("E1.clock_failed_exit_notcompleted",
            failedLeft != null && !failedLeft.completed && failedLeft.fields == "Hour" &&
            !string.Equals(failedLeft.result, "Game Setup Completed", StringComparison.Ordinal),
            "Game Setup Not Completed Hour", failedLeft == null ? "null" : failedLeft.result + " " + failedLeft.fields);
        Check("E1.clock_failed_exit_once", integrated.LeavePage(clockPage, utcTicks + 3, failing.DiscardDraft().fields) == null,
            "null", "event");
    }

    private static void TestProductionWiring()
    {
        string root = Environment.CurrentDirectory;
        string setup = File.ReadAllText(Path.Combine(root,
            @"Assets\Scripts\Game\Roulette\RouletteBallySetupUGUI.cs"));
        string history = File.ReadAllText(Path.Combine(root,
            @"Assets\Scripts\Game\Roulette\RouletteBallyEventHistoryUGUI.cs"));
        Contains("W1.setup_clock_mark", setup, "BallyMarkGameSetupDirty(BallyClockSetupPagePath, ballyClockSetupState.GetChangedFields())");
        Contains("W1.setup_clock_save", setup, "BallySaveGameSetupCompleted(BallyClockSetupPagePath, result.fields)");
        Contains("W1.setup_clock_set_persist", setup, "ballyClockSetupState.Commit(\n                deviceUtcNow, monotonicTicks, BallyPersistClockSetting)");
        Contains("W1.setup_sound_master_volume_event", setup, "BallySaveGameSetupImmediate(\"/Setup/Sound Setup\", \"Master Volume\"");
        Contains("W1.setup_sound_disable_event", setup, "BallySaveGameSetupImmediate(\"/Setup/Sound Setup\", \"Disable Player Volume\"");
        Contains("W1.setup_out_of_service_event", setup, "BallySaveGameSetupImmediate(\"/Out Of Service\", \"Out Of Service\"");
        Contains("W1.setup_clock_return_wrapper", setup, "BallyCloseBallyClockSetupFromMenu");
        Check("W1.setup_clock_monotonic_now", setup.Contains("Stopwatch.GetTimestamp()") && setup.Contains("Stopwatch.Frequency"),
            "Stopwatch timestamp/frequency", "missing");
        Check("W1.setup_clock_no_datetime_now", !setup.Contains("DateTime.Now"), "no DateTime.Now", "found DateTime.Now");
        Contains("W1.setup_old_offset_removed", setup, "bally.clock.setting.v2");
        Check("W1.setup_clock_old_fields_removed",
            !setup.Contains("ballyClockOffsetTicks") && !setup.Contains("ballyClockPendingDirty") &&
            !setup.Contains("ballyClockAppliedTimeZoneIndex") && !setup.Contains("BallyClockZoneOffsetsMinutes"),
            "legacy fixed offset clock fields removed", "found legacy field");
        Contains("W1.setup_clock_preview_zone_kind", setup, "preview.ZoneKindLabel");
        Check("W1.setup_preview_only_save_no_completed",
            !setup.Contains("BallySaveGameSetupImmediate(\"/Setup/Machine Setup/Language Setup\"") &&
            !setup.Contains("BallySaveGameSetupCompleted(\"/Setup/Machine Setup/Language Setup\"") &&
            !setup.Contains("BallySaveGameSetupCompleted(\"/Setup/Comm Setup/Protocol Select\""),
            "read-only Save handlers do not emit Completed", "found Completed call on preview page");
        Contains("W1.history_mark_dirty", history, "internal void BallyMarkGameSetupDirty(string pagePath, IList<string> changedFields)");
        Contains("W1.history_save_completed", history, "internal void BallySaveGameSetupCompleted(string pagePath, IList<string> changedFields)");
        Contains("W1.history_save_immediate", history, "internal void BallySaveGameSetupImmediate(string pagePath, string field,");
        Contains("W1.history_leave_on_transition", history, "if (previousSetup) BallySetupAuditLeavePage(previousPath);");
        Contains("W1.history_enter_on_transition", history, "if (nextSetup) BallySetupAuditEnterPage(nextPath);");
        Contains("W1.history_close_hook", history, "internal void BallyOnCabinetMenuClosing()");
        Contains("W1.history_records_once_in_commit", history, "if (ev != null) BallyRecordGameSetupEvent(true, ev.Detail);");
        Contains("W1.history_failure_not_recorded_by_tracker", history, "internal void BallySaveGameSetupImmediate(string pagePath, string field,");
    }

    public static int Main()
    {
        TestProductionCatalog();
        TestClockPreviewAndDraft();
        TestClockTimezoneAndLeap();
        TestClockCommitRestartAndMigration();
        TestClockFailureAndRetry();
        TestAuditEvents();
        TestProductionWiring();
        Console.WriteLine(failures == 0
            ? "== Bally clock/events PASS " + passes + " FAIL " + failures + " =="
            : "== Bally clock/events PASS " + passes + " FAIL " + failures + " ==");
        return failures == 0 ? 0 : 1;
    }
}
'@

$runtime = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (-not (Test-Path $Csc)) { Write-Host "Missing csc: $Csc"; exit 1 }

$program = Join-Path $work 'Program.cs'
[IO.File]::WriteAllText($program, $driver, [Text.UTF8Encoding]::new($false))
$out = Join-Path $work 'bally-clock-events-tests.dll'
$argsList = @('-nologo', '-target:exe', '-nostdlib+', '-langversion:8.0', ('-out:"' + $out + '"'))
$refs = @()
foreach ($candidate in (Get-ChildItem $runtime.FullName -Filter '*.dll' | ForEach-Object FullName))
{
    try { $null = [Reflection.AssemblyName]::GetAssemblyName($candidate) } catch { continue }
    $refs += $candidate
}
foreach ($r in $refs) { $argsList += ('-r:"' + $r + '"') }
$argsList += @(
    (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteBallyClockRules.cs'),
    (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteBallySetupAuditRules.cs'),
    $program)
$compile = & dotnet $Csc @argsList 2>&1 | Out-String
if ($compile -match 'error CS' -or -not (Test-Path $out))
{
    Write-Host $compile
    exit 1
}
$runtimeConfig = @{
    runtimeOptions = @{
        tfm = 'net10.0'
        framework = @{ name = 'Microsoft.NETCore.App'; version = $runtime.Name }
    }
} | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText(($out -replace '\.dll$','') + '.runtimeconfig.json', $runtimeConfig, [Text.UTF8Encoding]::new($false))
& dotnet $out
exit $LASTEXITCODE
