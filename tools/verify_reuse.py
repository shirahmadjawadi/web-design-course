"""Verify the published reuse manifest against the files actually shipped."""
from pathlib import Path
import hashlib
import json

root = Path(__file__).resolve().parents[1]
manifest = json.loads((root / 'docs/reuse-manifest.json').read_text(encoding='utf-8'))
for entry in manifest:
    target = (root / entry['target']).resolve()
    assert target.is_relative_to(root)
    assert hashlib.sha256(target.read_bytes()).hexdigest() == entry['copiedSha256'], entry['target']
    if not entry['adapted']:
        assert entry['sourceSha256'] == entry['copiedSha256'], entry['target']
print(f'Verified {len(manifest)} reused/adapted source entries.')
