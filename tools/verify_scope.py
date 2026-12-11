"""Check the design map without treating it as implementation evidence."""
from pathlib import Path
import json

root = Path(__file__).resolve().parents[1]
requirements = json.loads((root / 'docs/requirements.json').read_text(encoding='utf-8'))
pages = json.loads((root / 'docs/page-catalog.json').read_text(encoding='utf-8'))
cases = json.loads((root / 'docs/use-cases.json').read_text(encoding='utf-8'))
assert {r['number'] for r in requirements} == set(range(1, 62))
assert sum(r['priority'] == 'ضروری' for r in requirements) == 48
assert sum(r['priority'] == 'مطلوب' for r in requirements) == 13
page_names = {p['name'] for p in pages}
case_ids = {c['id'] for c in cases}
for requirement in requirements:
    assert requirement['pages'] and set(requirement['pages']) <= page_names
    assert requirement['useCases'] and set(requirement['useCases']) <= case_ids
for page in pages:
    assert page['routes'] and page['requirements'] and page['roles']
print(f'Design links verified: 61 requirements, {len(pages)} pages/components, {len(cases)} use cases.')
