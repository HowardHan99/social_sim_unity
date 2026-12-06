#!/usr/bin/env python3
"""Write <batch>/index.html: a grid of a unit-test batch's videos (tools/wsl/run_unit_test.sh or
run_reaction_test.sh output), one row per pedestrian type or reaction personality, one column per
condition x repetition, for reviewing the data by eye.

    python3 tools/make_unit_test_gallery.py /mnt/d/SEAN_trial_outputs/unit_test_actor_v2

Trials not finished yet are shown as empty cells, so it can be re-run while a batch is in progress.
Each cell lists the closest approach and, for scripted-robot runs, the robot's seeded avoidance
parameters (read from the trial's unity.log). The page plays the videos from the batch folder by
relative path, so open it from there.
"""
import csv
import html
import re
import sys
from pathlib import Path

TYPES = [("general_adult", "普通成人"), ("child", "小孩"), ("older_adult", "老人（助行器）"),
         ("dog_walker", "遛狗人"), ("cyclist", "骑车人"), ("wheelchair_user", "轮椅"), ("cane_user", "白手杖")]
PERSONALITIES = [("indifferent", "不反应（基线）"), ("phone", "看手机没注意"), ("photo", "拿手机拍照"),
                 ("yield", "让路（站到边上等）"),
                 ("scared", "受惊（惊吓后让开）"), ("surprised", "惊讶"), ("curious", "好奇（蹲下观察）"),
                 ("blocking", "挡路（BLOCKING）"), ("hurry", "赶时间（看表加速挤过去）")]
CONDITIONS = [("open", "开阔"), ("narrow", "窄通道 2 m"), ("sidewalk", "住宅街人行道")]
AVOID_RE = re.compile(r"\[ScriptedRobot\] seed=\d+ avoidance: onset=([\d.]+)m clearance=([\d.]+)m "
                      r"speedFactor=([\d.]+) recover=([\d.]+)m")


def first_distance_time(frames_csv, dist):
    """Time of the first capture frame at or under `dist` metres (the VQA decision point)."""
    for r in csv.DictReader(open(frames_csv)):
        if float(r["dist_to_pedestrian"]) <= dist:
            return float(r["t"])
    return None


def cell(batch, name, summary, cond_label, rep):
    trial = batch / name
    if name not in summary or not (trial / "pov_full.mp4").exists():
        return '<td class="pending">{} · 第 {} 次<br>未完成</td>'.format(cond_label, rep)
    s = summary[name]
    decision = first_distance_time(trial / "frames.csv", 6.0)
    info = "{} · 第 {} 次 · 最近 {:.2f} m".format(cond_label, rep, float(s["min_dist"]))
    log = trial / "unity.log"
    m = AVOID_RE.search(log.read_text(errors="replace")) if log.exists() else None
    if m:
        info += "<br>避让：{} m 起 · 中心距 {} m · 速度 ×{}".format(m.group(1), m.group(2), m.group(3))
    button = ' <button onclick="jump(this)">跳到 6 m</button>' if decision is not None else ""
    if s["status"] != "ok":
        info += ' <b class="bad">{}</b>'.format(html.escape(s["status"]))
    return ('<td><video data-t="{n}" data-dec="{d}" controls preload="metadata" muted src="{n}/pov_full_ov.mp4">'
            '</video><div class="m">{i}{b}</div></td>').format(
        n=name, d="" if decision is None else "{:.2f}".format(decision), i=info, b=button)


def main(batch):
    batch = Path(batch)
    summary = {r["trial"]: r for r in csv.DictReader(open(batch / "summary.csv"))} if (batch / "summary.csv").exists() else {}
    present = {r["condition"] for r in summary.values()}
    cols = [(c, label, rep) for c, label in CONDITIONS if c in present or not present for rep in (1, 2, 3)]
    # The summary's "type" column holds the pedestrian type (actor batch) or personality (reaction batch).
    kinds = {r["type"] for r in summary.values()}
    row_list = PERSONALITIES if kinds & {k for k, _ in PERSONALITIES} else TYPES
    head = "".join("<th>{} r{}</th>".format(label, rep) for _, label, rep in cols)
    rows = []
    for t, tname in row_list:
        cells = "".join(cell(batch, "{}_{}_r{}".format(t, c, rep), summary, label, rep) for c, label, rep in cols)
        rows.append("<tr><th>{}</th>{}</tr>".format(tname, cells))
    done = sum(1 for r in summary.values() if r["status"] == "ok")
    page = """<!doctype html><meta charset="utf-8"><title>Unit Test 视频</title>
<style>body{{font:13px system-ui,sans-serif;margin:12px;background:#111;color:#ddd}}table{{border-collapse:collapse}}
th{{padding:4px;text-align:left;white-space:nowrap}}td{{padding:4px;vertical-align:top}}video{{width:300px;display:block;background:#000}}
.m{{width:300px;font-size:12px;color:#aaa;margin-top:2px}}button{{font-size:11px}}.bad{{color:#f77}}
td.pending{{width:300px;height:170px;color:#666;border:1px dashed #333;text-align:center}}
.bar{{position:sticky;top:0;background:#111;padding:6px 0;z-index:2}}</style>
<div class="bar">{batch} · {done}/{total} 完成 · 视频：
<label><input type="radio" name="k" value="pov_full_ov" checked onchange="kind(this.value)"> 带距离叠加</label>
<label><input type="radio" name="k" value="pov_full" onchange="kind(this.value)"> 干净（VLM 看到的画面）</label>
 · <label><input type="checkbox" id="stop"> 播到 6 m 自动暂停</label></div>
<table><tr><th></th>{head}</tr>{rows}</table>
<script>
function kind(k){{document.querySelectorAll('video').forEach(v=>{{v.src=v.dataset.t+'/'+k+'.mp4'}})}}
function jump(b){{const v=b.closest('td').querySelector('video');v.currentTime=+v.dataset.dec;v.pause()}}
document.querySelectorAll('video').forEach(v=>v.addEventListener('timeupdate',()=>{{
 const d=+v.dataset.dec; if(v.dataset.dec&&document.getElementById('stop').checked&&v.currentTime>=d&&v.currentTime<d+0.5)v.pause()}}))
</script>""".format(batch=html.escape(batch.name), done=done, total=len(row_list) * len(cols), head=head, rows="".join(rows))
    (batch / "index.html").write_text(page, encoding="utf-8")
    print("wrote {} ({} trials ok)".format(batch / "index.html", done))


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "/mnt/d/SEAN_trial_outputs/unit_test_actor_v2")
