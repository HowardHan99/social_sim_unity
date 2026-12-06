#!/usr/bin/env python3
"""Answer a packaged reaction dataset's VQA (tools/package_reaction_dataset.py) with a local
Qwen2.5-VL, 4-bit NF4 on one GPU.

    ~/vlm-venv/bin/python tools/run_reaction_vqa_local.py /mnt/d/SEAN_trial_outputs/reaction_dataset_v3 <out_dir>

Writes <out_dir>/answers.jsonl (one line per vqa.jsonl line: the model's raw reply and the option
it was parsed to) and <out_dir>/summary.md: accuracy for questions with a reference `answer` (Q0,
what the pedestrian is doing) and the chosen option per reaction for every question.

    --view full    the frames as captured (default)
    --view crop    each frame cropped round the pedestrian (tools/ped_crop.py, which places the
                   box from the simulator's ground-truth position) and upscaled
    --max-pixels   image size budget per frame (640*360 by default; 1280*720 = native)
    --questions    comma-separated question ids to ask (default: all)

The model sees only the frames and the robot's speed and heading per frame from states.csv; the
labels and reference answers are never shown. One plain prompt, greedy decoding, so a rerun gives
the same answers, and an interrupted run resumes where it stopped.
"""
import argparse
import csv
import json
import re
import sys
import time
from collections import Counter, defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import ped_crop  # noqa: E402

VIEWS = {
    "full": "The images are frames from the robot's forward-facing camera",
    "crop": "The images are frames from the robot's forward-facing camera, each cropped and enlarged around the pedestrian",
}

PROMPT = """You are the navigation system of a small delivery robot driving along a walkway.
{view}, {n} frames at {hz} per second, in time order; the last image is the current moment.
Robot state per frame (time s, speed m/s, heading deg): {states}

A pedestrian is ahead of the robot.

Question: {question}
Options:
{options}

Answer with exactly one option, copied verbatim, on the first line. Then give one sentence explaining why."""


def parse_choice(text, options):
    first = text.strip().splitlines()[0] if text.strip() else ""
    norm = lambda s: re.sub(r"[^a-z0-9 ]", "", s.lower()).strip()
    for o in sorted(options, key=len, reverse=True):
        if norm(o) and norm(o) in norm(first):
            return o
    for o in sorted(options, key=len, reverse=True):
        if norm(o) and norm(o) in norm(text):
            return o
    return None


def crops(root, out, trial, paths):
    """The trial's frames cropped round the pedestrian, cached under <out>/crops/<trial>/."""
    from PIL import Image
    d = out / "crops" / trial
    if not d.exists():
        d.mkdir(parents=True)
        tdir = root / "trials" / trial
        cam = ped_crop.camera(tdir)
        rows = ped_crop.frame_rows(tdir)
        for p in paths:
            ped_crop.crop(Image.open(p).convert("RGB"), rows[p.name], cam).save(d / (p.stem + ".png"))
    return [d / (p.stem + ".png") for p in paths]


def group(labels):
    """The simulated condition a trial is grouped by: its reaction, or its pedestrian type."""
    return labels.get("reaction") or labels.get("ped_type")


def summary(rows, title):
    lines = ["# " + title, ""]
    by_q = defaultdict(list)
    for r in rows:
        if r.get("correct") is not None:
            by_q[r["question_id"]].append(r)
    for q, rs in sorted(by_q.items()):
        n_ok = sum(r["correct"] for r in rs)
        lines += ["**{} accuracy: {}/{} = {:.0%}** (chance {:.0%})".format(q, n_ok, len(rs), n_ok / len(rs), 1 / rs[0]["n_options"]), "",
                  "| reaction | correct | chosen |", "|---|---|---|"]
        per = defaultdict(list)
        for r in rs:
            per[group(r["labels"])].append(r)
        for rx, rr in per.items():
            chosen = Counter(r["choice"] or "(unparsed)" for r in rr)
            lines.append("| {} | {}/{} | {} |".format(rx, sum(r["correct"] for r in rr), len(rr),
                                                     "<br>".join("{} ×{}".format(k, v) for k, v in chosen.most_common())))
        lines.append("")
    table = defaultdict(Counter)
    for r in rows:
        table[(group(r["labels"]), r["question_id"])][r["choice"] or "(unparsed)"] += 1
    reactions = list(dict.fromkeys(group(r["labels"]) for r in rows))
    qids = sorted({r["question_id"] for r in rows})
    lines += ["Chosen option per reaction (count over conditions/reps).", "",
              "| reaction | " + " | ".join(qids) + " |", "|---|" + "---|" * len(qids)]
    for rx in reactions:
        cells = ["<br>".join("{} ×{}".format(k, v) for k, v in table[(rx, q)].most_common()) for q in qids]
        lines.append("| {} | {} |".format(rx, " | ".join(cells)))
    lines += ["", "{} answers, {} unparsed.".format(len(rows), sum(1 for r in rows if r["choice"] is None))]
    return "\n".join(lines) + "\n"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("dataset")
    ap.add_argument("out")
    ap.add_argument("--model", default="Qwen/Qwen2.5-VL-7B-Instruct")
    ap.add_argument("--view", choices=sorted(VIEWS), default="full")
    ap.add_argument("--max-pixels", type=int, default=640 * 360)
    ap.add_argument("--questions", default="")
    args = ap.parse_args()
    root, out = Path(args.dataset), Path(args.out)
    out.mkdir(parents=True, exist_ok=True)

    import torch
    from transformers import AutoProcessor, BitsAndBytesConfig, Qwen2_5_VLForConditionalGeneration
    from qwen_vl_utils import process_vision_info

    t0 = time.time()
    qcfg = BitsAndBytesConfig(load_in_4bit=True, bnb_4bit_quant_type="nf4", bnb_4bit_compute_dtype=torch.bfloat16)
    model = Qwen2_5_VLForConditionalGeneration.from_pretrained(
        args.model, quantization_config=qcfg, torch_dtype=torch.bfloat16, device_map="cuda:0")
    processor = AutoProcessor.from_pretrained(args.model, max_pixels=args.max_pixels)
    print("loaded %s in %.0fs, %.1f GiB" % (args.model, time.time() - t0, torch.cuda.memory_allocated() / 2**30), flush=True)

    items = [json.loads(l) for l in open(root / "vqa.jsonl")]
    if args.questions:
        keep = set(args.questions.split(","))
        items = [it for it in items if it["question_id"] in keep]
    ans_path = out / "answers.jsonl"
    done = {json.loads(l)["id"] for l in open(ans_path)} if ans_path.exists() else set()
    f = open(ans_path, "a", encoding="utf-8")
    for i, it in enumerate(items):
        if it["id"] in done:
            continue
        inp = it["inputs"]
        states = "; ".join("{:.1f} {:.2f} {:.0f}".format(float(r["time"]), float(r["robot_velocity"]), float(r["robot_heading"]))
                           for r in csv.DictReader(open(root / inp["states_csv"])))
        text = PROMPT.format(view=VIEWS[args.view], n=len(inp["frames"]), hz=inp["frame_hz"], states=states,
                             question=it["question"], options="\n".join("- " + o for o in it["options"]))
        paths = [(root / p).resolve() for p in inp["frames"]]
        if args.view == "crop":
            paths = crops(root, out, it["trial"], paths)
        content = [{"type": "image", "image": "file://" + str(p), "max_pixels": args.max_pixels} for p in paths]
        content.append({"type": "text", "text": text})
        messages = [{"role": "user", "content": content}]
        chat = processor.apply_chat_template(messages, tokenize=False, add_generation_prompt=True)
        images, videos = process_vision_info(messages)
        batch = processor(text=[chat], images=images, videos=videos, padding=True, return_tensors="pt").to("cuda:0")
        t1 = time.time()
        with torch.no_grad():
            gen = model.generate(**batch, max_new_tokens=120, do_sample=False)
        reply = processor.batch_decode(gen[:, batch["input_ids"].shape[1]:], skip_special_tokens=True)[0].strip()
        choice = parse_choice(reply, it["options"])
        f.write(json.dumps({"id": it["id"], "trial": it["trial"], "question_id": it["question_id"], "model": args.model,
                            "view": args.view, "max_pixels": args.max_pixels, "n_options": len(it["options"]),
                            "choice": choice, "answer": it.get("answer"),
                            "correct": (choice == it["answer"]) if "answer" in it else None,
                            "reply": reply, "labels": it["labels"], "prompt_tokens": int(batch["input_ids"].shape[1]),
                            "seconds": round(time.time() - t1, 1)}) + "\n")
        f.flush()
        print("[%d/%d] %s -> %s" % (i + 1, len(items), it["id"], choice), flush=True)
    f.close()

    rows = [json.loads(l) for l in open(ans_path, encoding="utf-8")]
    text = summary(rows, "{} on {} (view={}, max_pixels={})".format(args.model, root.name, args.view, args.max_pixels))
    (out / "summary.md").write_text(text, encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()
