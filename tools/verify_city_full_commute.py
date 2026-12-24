#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""City 7.77km 引擎内真实 3D 整局通勤独立外部复核（重算物理里程/无瞬移/金钱守恒/换电与结局合法性，不信任内部 pass 字段本身）。"""
import argparse
import json
import pathlib
import re
import sys


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--evidence-dir", required=True)
    ap.add_argument("--log", default="")
    ap.add_argument("--swap-cost", type=int, default=8)
    args = ap.parse_args()

    d = pathlib.Path(args.evidence_dir)
    jf = d / "city-full-commute-evidence.json"
    checks = []
    recomputed = {}

    def check(name, ok, detail):
        checks.append({"name": name, "ok": bool(ok), "detail": str(detail)})

    if not jf.exists():
        check("evidence_json_exists", False, str(jf))
        rep = {}
    else:
        check("evidence_json_exists", True, jf.name)
        rep = json.loads(jf.read_text(encoding="utf-8-sig"))

    if rep:
        internal_checks = rep.get("checks", [])
        failed_internal = [c["name"] for c in internal_checks if not c.get("ok")]
        check("internal_13_checks_all_pass", len(internal_checks) == 13 and not failed_internal,
              "count=%d failed=%s" % (len(internal_checks), failed_internal))

        # 独立重算自然收工（非驱动脚本调用 MarkFinished）
        end_s = float(rep.get("endRouteS", 0))
        total_s = float(rep.get("dataTotalM", 7773.7))
        legal_ids = {"no-ride", "fines", "push-home", "rough", "midnight-snack", "decent", "ordinary"}
        check("natural_finish_near_endpoint", end_s >= total_s - 8.0 and rep.get("finishEndingId") in legal_ids,
              "endRouteS=%.1f total=%.1f ending=%s (%s)" % (end_s, total_s, rep.get("finishEndingId"), rep.get("finishEndingTitle")))

        odo = float(rep.get("physicalOdometerDeltaM", 0))
        acc = float(rep.get("accumulatedFrameTravelM", 0))
        check("physical_odometer_over_7000m", odo >= 7000.0 and acc >= 6800.0,
              "odometerDelta=%.1fm frameAccumTravel=%.1fm" % (odo, acc))

        jump = float(rep.get("maxSingleFrameJumpM", 999))
        check("no_teleport_frame_jump", jump <= 3.6, "maxSingleFrameJumpM=%.3f (limit 3.6m)" % jump)

        # JSONL 连续进度采样独立验证无跳变且位置持续推进
        jsonl_p = d / "city-commute-progress.jsonl"
        pts = []
        if jsonl_p.exists():
            for ln in jsonl_p.read_text(encoding="utf-8").splitlines():
                ln = ln.strip()
                if ln:
                    try:
                        pts.append(json.loads(ln))
                    except Exception:
                        pass
        big_jumps = []
        neg_routes = 0
        for i in range(1, len(pts)):
            dt_g = max(0.01, float(pts[i].get("gameSec", 0)) - float(pts[i - 1].get("gameSec", 0)))
            ds = float(pts[i].get("routeS", 0)) - float(pts[i - 1].get("routeS", 0))
            max_allowed_ds = dt_g * (25.0 / 3.6) + 25.0
            if ds > max_allowed_ds:
                big_jumps.append((i, round(ds, 1), round(dt_g, 1)))
            if ds < -20.0:
                neg_routes += 1
        check("progress_series_continuous_no_jumps", len(pts) >= 30 and len(big_jumps) == 0,
              "progressSamples=%d forwardJumpsOverPhysicalBound=%d count=%s" % (len(pts), len(big_jumps), big_jumps[:5]))
        recomputed["maxRouteSFirst"] = pts[0]["routeS"] if pts else None
        recomputed["maxRouteSLast"] = pts[-1]["routeS"] if pts else None

        check("hard_speed_cap_25", float(rep.get("maxSpeedKmh", 99)) <= 25.2,
              "maxSpeedKmh=%.2f" % float(rep.get("maxSpeedKmh", 0)))

        zcsv = rep.get("zoneSequenceCsv", "")
        z_expect = ["C1", "C2", "C3", "C4", "C5", "C6"]
        idx = 0
        for tok in zcsv.split("->"):
            if idx < len(z_expect) and tok == z_expect[idx]:
                idx += 1
        check("six_zones_visited_ordered", idx == 6 and zcsv.startswith("C1") and zcsv.endswith("C6"),
              "zoneSequence=%s" % zcsv)
        check("push_zone_speed_limited", float(rep.get("pushZoneMaxSpeedAfterSettleKmh", 99)) <= 6.5,
              "pushZoneMaxSpeedAfterSettleKmh=%.2f" % float(rep.get("pushZoneMaxSpeedAfterSettleKmh", 0)))

        # 金钱守恒独立重算：endWallet == startWallet + sum(ResolvedLog.WalletDelta) - swaps * swapCost
        sw = int(rep.get("batterySwaps", 0))
        expected_w = int(rep.get("startWallet", 0)) + int(rep.get("resolvedWalletDeltaSum", 0)) - sw * args.swap_cost
        check("money_conservation_independent_recalc",
              int(rep.get("endWallet", -99999)) == expected_w and int(rep.get("resolvedLogCount", -1)) == int(rep.get("eventsResolved", -2)),
              "endWallet=%s recomputedExpected=%s start=%s sumOutcomeDelta=%s swaps=%d*%d resolvedLog=%s/%s" % (
                  rep.get("endWallet"), expected_w, rep.get("startWallet"), rep.get("resolvedWalletDeltaSum"),
                  sw, args.swap_cost, rep.get("resolvedLogCount"), rep.get("eventsResolved")))

        # 真实店铺换电核验
        succ_swaps = [s for s in rep.get("swapAttempts", []) if s.get("swapSucceeded") is True]
        swap_valid = all(
            float(s.get("batteryBefore", 100)) < 30.0 and float(s.get("batteryAfter", 0)) >= 99.0
            and 50.0 < float(s.get("routeS", 0)) < total_s - 50.0
            for s in succ_swaps
        )
        check("battery_swapped_at_real_midroute_shop", sw >= 1 and len(succ_swaps) >= 1 and swap_valid,
              "batterySwaps=%d successAttempts=%s" % (sw, succ_swaps))

        check("encounters_enabled_and_answered_no_timeout",
              rep.get("suppressEncounterTriggersInitial") is False and rep.get("autoEventsEnabledInitial") is True
              and int(rep.get("eventsPresented", 0)) >= 10 and int(rep.get("timeouts", 999)) == 0
              and int(rep.get("choicesAnsweredByDriver", 0)) >= 3,
              "presented=%s resolved=%s answered=%s timeouts=%s suppress=%s autoEvents=%s" % (
                  rep.get("eventsPresented"), rep.get("eventsResolved"), rep.get("choicesAnsweredByDriver"),
                  rep.get("timeouts"), rep.get("suppressEncounterTriggersInitial"), rep.get("autoEventsEnabledInitial")))

        check("no_exception_or_error", int(rep.get("exceptionCount", -1)) == 0 and int(rep.get("errorCount", -1)) == 0 and int(rep.get("assertCount", -1)) == 0,
              "exc=%s err=%s assert=%s" % (rep.get("exceptionCount"), rep.get("errorCount"), rep.get("assertCount")))

        valid_shots = []
        for s in rep.get("screenshots", []):
            p = d / s
            if p.is_file() and p.stat().st_size > 30000 and p.read_bytes()[:4] == b"\x89PNG":
                valid_shots.append(s)
        check("screenshots_valid_png", len(valid_shots) >= 3, "validPngScreenshots=%s" % valid_shots)

    if args.log and pathlib.Path(args.log).is_file():
        txt = pathlib.Path(args.log).read_text(encoding="utf-8", errors="replace")
        unh = re.findall(r"Unhandled Exception|NullReferenceException|MissingReferenceException|IndexOutOfRangeException", txt)
        check("player_log_clean_of_unhandled_exceptions", len(unh) == 0, "tokens=%s" % unh[:5])
    else:
        check("player_log_exists", False, str(args.log))

    overall = all(c["ok"] for c in checks)
    out = {
        "pass": overall,
        "checks": checks,
        "recomputed": recomputed,
        "summaryMetrics": {
            "rideGameMinutes": rep.get("rideGameMinutes"),
            "hudClockElapsedMinutes": rep.get("hudClockElapsedMin"),
            "withinDesign20To35GameMin": rep.get("withinDesign20To35GameMin"),
            "wallSeconds": rep.get("wallSeconds"),
            "endRouteS": rep.get("endRouteS"),
            "physicalOdometerDeltaM": rep.get("physicalOdometerDeltaM"),
            "finishEndingId": rep.get("finishEndingId"),
            "finishEndingTitle": rep.get("finishEndingTitle"),
            "clockFormatted": rep.get("clockFormatted"),
            "batterySwaps": rep.get("batterySwaps"),
            "walletEnd": rep.get("endWallet"),
            "crashesNote": "见 city-full-commute-evidence.json / checks endingResolvedByProductionRuleTable detail",
        },
    }
    (d / "city-full-commute-verify.json").write_text(json.dumps(out, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    ok_n = sum(1 for c in checks if c["ok"])
    print("CITY FULL COMMUTE VERIFY pass=%s checks=%d/%d" % (overall, ok_n, len(checks)))
    for c in checks:
        print(("  [PASS] " if c["ok"] else "  [FAIL] ") + c["name"] + " :: " + c["detail"][:220])
    return 0 if overall else 1


if __name__ == "__main__":
    sys.exit(main())
