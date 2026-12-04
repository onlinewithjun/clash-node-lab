"""Read the running profile for the local Node process, never write it."""

import json
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / ".deps"))
import yaml

try:
    source = pathlib.Path(sys.argv[1])
    config = yaml.safe_load(source.read_bytes())
    snapshot = {key: config[key] for key in (
        "proxies", "proxy-groups", "proxy-providers", "dns", "hosts",
    ) if key in config}
    sys.stdout.buffer.write(json.dumps(snapshot, ensure_ascii=False).encode("utf-8"))
except Exception:
    sys.stderr.write("Cannot read active profile.\n")
    sys.exit(1)
