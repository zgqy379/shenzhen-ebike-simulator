#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""M0Demo 单进程连续多局耐久测试独立外部复核（不修改游戏内任何判据，只读证据 JSON、生产台账与运行日志）。"""
import argparse
import json
import pathlib
import re
import sys


def load_json(p):
    return json.loads(pathlib.Path(p).read_text(encoding="utf-8-sig"))


def find_round_list(obj):
    if isinstance(obj, list):
        return [x for x in obj if isinstance(x, dict) and ("round" in x or "Round" in x)]
    if isinstance(obj, dict):
        for v in obj.values():
            if isinstance(v, list):
                lst = find_round_list(v)
                if lst:
                    return lst
    return []


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--evidence-dir", required=True)
    ap.add_argument("--log", default="", help="Unity -logFile 输出日志")
    ap.add_argument("--rounds-json", default="", help="生产代码写出的 m0-loop-rounds.json")
    ap.add_argument("--expected-rounds", type=int, default=10)
    args = ap.parse_args()

    d = pathlib.Path(args.evidence_dir)
    jf = d / "m0-endurance-evidence.json"
    out = {"pass": False, "checks": [], "errors": []}

    def check(name, ok, detail):
        out["checks"].append({"name": name, "ok": bool(ok), "detail": detail})

    if not jf.exists():
        check("evidence_json_exists", False, str(jf))
    else:
        check("evidence_json_exists", True, str(jf.name))
        rep = load_json(jf)
        rounds = rep.get("rounds", [])
        n_exp = args.expected_rounds
        check("completed_target_rounds", len(rounds) == n_exp and rep.get("completedRounds") == n_exp,
              "rounds=%d target=%d completedRounds=%s" % (len(rounds), n_exp, rep.get("completedRounds")))

        run_idx = [r.get("runIndex") for r in rounds]
        check("sequential_run_index", run_idx == list(range(rep.get("firstRunIndex", 1), rep.get("firstRunIndex", 1) + len(rounds))),
              "runIndices=%s" % run_idx)

        sec_bad = [r.get("roundNo") for r in rounds if not r.get("sectionOrderOk")]
        check("each_round_s1_to_s5_order", len(sec_bad) == 0, "failedRounds=%s seq=%s" % (sec_bad, [r.get("sectionsCsv") for r in rounds]))

        dist_bad = [(r.get("roundNo"), r.get("odometerAtSummaryM")) for r in rounds
                    if not (194.0 <= float(r.get("odometerAtSummaryM", 0)) <= 260.0)]
        check("each_round_195m_finish_distance", len(dist_bad) == 0, "outOfBand=%s" % dist_bad)

        spd_bad = [(r.get("roundNo"), r.get("maxSpeedKmh")) for r in rounds if float(r.get("maxSpeedKmh", 99)) > 25.1]
        check("hard_speed_cap_25_all_rounds", len(spd_bad) == 0, "over25=%s" % spd_bad)

        stall_bad = [(r.get("roundNo"), r.get("maxStallSec")) for r in rounds if float(r.get("maxStallSec", 999)) > 20.0]
        check("no_deadlock_stall_per_round", len(stall_bad) == 0, "stallOver20s=%s" % stall_bad)

        dur_vals = [float(r.get("durationWallSec", 0)) for r in rounds]
        check("round_wall_durations_positive_bounded", all(10.0 <= x < 240.0 for x in dur_vals),
              "min=%.1fs max=%.1fs mean=%.1fs totalWallSec=%s" % (min(dur_vals) if dur_vals else 0, max(dur_vals) if dur_vals else 0,
                                                                sum(dur_vals) / len(dur_vals) if dur_vals else 0,
                                                                rep.get("totalWallSec")))

        check("single_scene_no_reload_same_bridge",
              rep.get("sameSceneAndBridgeInstance") is True and rep.get("sceneReloadCountAfterStart", -1) == 0,
              "sameSceneAndBridgeInstance=%s sceneReloadCountAfterStart=%s" % (rep.get("sameSceneAndBridgeInstance"), rep.get("sceneReloadCountAfterStart")))

        check("no_exception_error_assert_in_probe",
              rep.get("exceptionCount") == 0 and rep.get("errorCount") == 0 and rep.get("assertCount") == 0,
              "exc=%s err=%s assert=%s samples=%s" % (rep.get("exceptionCount"), rep.get("errorCount"), rep.get("assertCount"),
                                                      (rep.get("errorSamples") or [])[:3]))

        shots = [s for s in rep.get("screenshots", []) if (d / s).is_file() and (d / s).stat().st_size > 40000]
        check("summary_screenshots_present", len(shots) >= 1, "screenshots=%s" % shots)
        check("internal_report_pass_flag", rep.get("pass") is True, "pass=%s failReason=%s" % (rep.get("pass"), rep.get("failReason")))

    # 独立交叉核对生产代码自身写的 m0-loop-rounds.json（M0EventRideBridge.FinishRun 结算账本）
    if args.rounds_json and pathlib.Path(args.rounds_json).is_file():
        raw = load_json(args.rounds_json)
        ledger = find_round_list(raw)
        by_r = {int(x.get("round", x.get("Round"))): x for x in ledger if ("round" in x or "Round" in x)}
        exp_list = list(range(1, args.expected_rounds + 1))
        missing = [r for r in exp_list if r not in by_r]
        check("production_ledger_has_all_rounds", len(missing) == 0, "missingRoundInProductionLedger=%s ledgerTotal=%d" % (missing, len(ledger)))
        led_bad = []
        for r in exp_list:
            x = by_r.get(r)
            if not x:
                continue
            dist_v = x.get("distanceM", x.get("DistanceM", 0))
            dur_v = x.get("durationSeconds", x.get("DurationSeconds", 0))
            if not (194.5 <= float(dist_v) <= 260.0) or float(dur_v) <= 5:
                led_bad.append((r, dist_v, dur_v))
        check("production_ledger_dist_time_valid", len(led_bad) == 0, "badLedgerRows=%s" % led_bad)
        timeouts = [r for r in exp_list if by_r.get(r, {}).get("isTimeout", by_r.get(r, {}).get("IsTimeout")) is True]
        check("production_ledger_no_timeouts", len(timeouts) == 0, "timeoutRounds=%s" % timeouts)
    else:
        check("production_ledger_file_exists", False, str(args.rounds_json))

    if args.log and pathlib.Path(args.log).is_file():
        txt = pathlib.Path(args.log).read_text(encoding="utf-8", errors="replace")
        unhandled = re.findall(r"Unhandled Exception|NullReferenceException|MissingReferenceException|IndexOutOfRangeException", txt)
        round_ok_logs = re.findall(r"\[M0Endurance\] ROUND_OK #(\d+)", txt)
        check("player_log_no_unhandled_or_nullref", len(unhandled) == 0, "exceptionTokens=%s" % unhandled[:5])
        check("player_log_round_ok_lines", sorted(int(x) for x in round_ok_logs)[:args.expected_rounds] == list(range(1, args.expected_rounds + 1)),
              "roundOkCount=%d" % len(round_ok_logs))
    else:
        check("player_log_exists", False, str(args.log))

    out["pass"] = all(c["ok"] for c in out["checks"])
    out_path = d / "m0-endurance-verify.json"
    out_path.write_text(json.dumps(out, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    ok_cnt = sum(1 for c in out["checks"] if c["ok"])
    print("M0 ENDURANCE VERIFY pass=%s checks=%d/%d" % (out["pass"], ok_cnt, len(out["checks"])))
    for c in out["checks"]:
        print(("  [PASS] " if c["ok"] else "  [FAIL] ") + c["name"] + " :: " + c["detail"][:200])
    return 0 if out["pass"] else 1


if __name__ == "__main__":
    sys.exit(main())
