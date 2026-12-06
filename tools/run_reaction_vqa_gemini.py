#!/usr/bin/env python3
"""Answer a packaged reaction dataset's VQA with a Gemini model through the Gemini API: the same
prompt, inputs, parsing and summary as tools/run_reaction_vqa_local.py, only the model differs.

    ~/vlm-venv/bin/python tools/run_reaction_vqa_gemini.py <dataset> <out_dir> --env /mnt/d/SEAN-SOCIAL-REASONING/.env
    ~/vlm-venv/bin/python tools/run_reaction_vqa_gemini.py --list-models --env ...

The API key is read from the .env file (a GEMINI_API_KEY= or Gemini_key= line, or a file holding
only the key) and is never printed or written to the outputs. Frames are sent at native
resolution unless --max-side is given. temperature 0, so reruns are close to deterministic.
"""
import argparse
import csv
import io
import json
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from run_reaction_vqa_local import PROMPT, VIEWS, crops, parse_choice, summary  # noqa: E402


def read_key(env):
    lines = [l.strip() for l in open(env, encoding="utf-8-sig") if l.strip() and not l.strip().startswith("#")]
    for l in lines:
        if "=" in l:
            name, value = l.split("=", 1)
            if name.strip().lower() in ("gemini_api_key", "gemini_key", "google_api_key"):
                return value.strip().strip('"').strip("'")
    if len(lines) == 1 and "=" not in lines[0]:
        return lines[0]
    sys.exit("no Gemini key found in " + env)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("dataset", nargs="?")
    ap.add_argument("out", nargs="?")
    ap.add_argument("--env", required=True)
    ap.add_argument("--model", default="gemini-2.5-flash")
    ap.add_argument("--view", choices=sorted(VIEWS), default="full")
    ap.add_argument("--max-side", type=int, default=0, help="downscale so the longer side is at most this (0 = native)")
    ap.add_argument("--questions", default="")
    ap.add_argument("--list-models", action="store_true")
    args = ap.parse_args()

    from google import genai
    from google.genai import types
    from PIL import Image
    client = genai.Client(api_key=read_key(args.env))
    if args.list_models:
        for m in client.models.list():
            if "generateContent" in (m.supported_actions or []):
                print(m.name)
        return

    root, out = Path(args.dataset), Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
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
        parts = []
        for p in paths:
            im = Image.open(p).convert("RGB")
            if args.max_side and max(im.size) > args.max_side:
                im.thumbnail((args.max_side, args.max_side))
            buf = io.BytesIO()
            im.save(buf, format="JPEG", quality=92)
            parts.append(types.Part.from_bytes(data=buf.getvalue(), mime_type="image/jpeg"))
        parts.append(text)
        t1 = time.time()
        for attempt in range(5):
            try:
                resp = client.models.generate_content(model=args.model, contents=parts,
                                                      config=types.GenerateContentConfig(temperature=0))
                reply = (resp.text or "").strip()
                break
            except Exception as e:   # rate limits and transient server errors
                wait = 10 * (attempt + 1)
                print("  retry in %ds: %s" % (wait, str(e)[:160]), flush=True)
                time.sleep(wait)
        else:
            sys.exit("giving up on " + it["id"])
        choice = parse_choice(reply, it["options"])
        f.write(json.dumps({"id": it["id"], "trial": it["trial"], "question_id": it["question_id"], "model": args.model,
                            "view": args.view, "max_side": args.max_side, "n_options": len(it["options"]),
                            "choice": choice, "answer": it.get("answer"),
                            "correct": (choice == it["answer"]) if "answer" in it else None,
                            "reply": reply, "labels": it["labels"], "seconds": round(time.time() - t1, 1)}) + "\n")
        f.flush()
        print("[%d/%d] %s -> %s" % (i + 1, len(items), it["id"], choice), flush=True)
    f.close()

    rows = [json.loads(l) for l in open(ans_path, encoding="utf-8")]
    text = summary(rows, "{} on {} (view={}, max_side={})".format(args.model, root.name, args.view, args.max_side or "native"))
    (out / "summary.md").write_text(text, encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()
