"""Create GitHub issues from one text file (used for UI review findings).

    python tools/file-issues.py findings.txt --dry-run     show what would be filed
    python tools/file-issues.py findings.txt               file them, in file order, and print each link

The file holds blocks. Each block starts with a header line, then the issue body in Markdown:

    === Title of the issue | bug,pick
    Body text...

Labels are comma-separated and must exist in the repository. The repository is the one `gh` sees from the
current directory (or pass --repo owner/name).
"""
import argparse
import os
import subprocess
import sys
import tempfile


def parse(text):
    blocks = []
    current = None
    for line in text.splitlines(keepends=True):
        if line.startswith("=== "):
            if current:
                blocks.append(current)
            head = line[4:].strip()
            if "|" not in head:
                raise SystemExit(f"header without '| labels': {head}")
            title, labels = (s.strip() for s in head.rsplit("|", 1))
            current = {"title": title, "labels": labels, "body": []}
        elif current is not None:
            current["body"].append(line)
        elif line.strip():
            raise SystemExit("text before the first '=== ' header")
    if current:
        blocks.append(current)
    for b in blocks:
        b["body"] = "".join(b["body"]).strip() + "\n"
        if not b["title"] or not b["body"].strip():
            raise SystemExit(f"empty title or body: {b['title']!r}")
    return blocks


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("file")
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--repo", default=None)
    args = ap.parse_args()

    blocks = parse(open(args.file, encoding="utf-8").read())
    if not blocks:
        raise SystemExit("no '=== ' blocks found")
    for b in blocks:
        if args.dry_run:
            print(f"[{b['labels']}] {b['title']}  ({len(b['body'].splitlines())} body lines)")
            continue
        with tempfile.NamedTemporaryFile("w", encoding="utf-8", suffix=".md", delete=False) as f:
            f.write(b["body"])
            path = f.name
        cmd = ["gh", "issue", "create", "--title", b["title"], "--label", b["labels"], "--body-file", path]
        if args.repo:
            cmd += ["--repo", args.repo]
        r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8")
        os.unlink(path)
        if r.returncode != 0:
            print(f"FAILED at: {b['title']}\n{r.stderr}", file=sys.stderr)
            raise SystemExit(1)
        print(f"{r.stdout.strip()} | {b['title']}")


if __name__ == "__main__":
    main()
