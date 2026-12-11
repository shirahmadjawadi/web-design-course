"""Conservative text screening; manual content and binary review is still required."""
from pathlib import Path
import re
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
paths = subprocess.check_output(
    ['git', '-C', str(root), 'ls-files', '--cached', '--others', '--exclude-standard', '-z']
).decode('utf-8').split('\0')
patterns = {
    'institution identity': r'\u062f\u0627\u0646\u0634\u06af\u0627\u0647\s+\u0635\u0646\u0639\u062a\u06cc\s+\u0642\u0645',
    'GitHub token': r'\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})',
    'private key': r'-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----',
    'database connection': r'(?i)\b(?:Server|Data Source)\s*=\s*[^;\s]+',
    'user secrets registration': r'<UserSecretsId\s*>',
    'absolute workstation path': r'[A-Za-z]:[\\/](?:users|Users)[\\/]',
}
text_suffixes = {'.cs', '.razor', '.json', '.resx', '.js', '.css', '.md', '.txt', '.html', '.svg', '.py', '.csproj', '.props', '.sln', '.yml', '.yaml'}
findings = []
count = 0
for name in sorted(set(filter(None, paths))):
    path = root / name
    if not path.is_file() or (path.suffix not in text_suffixes and path.name not in {'.gitignore', '.gitattributes'}):
        continue
    count += 1
    content = path.read_text(encoding='utf-8-sig')
    for label, pattern in patterns.items():
        if re.search(pattern, content):
            findings.append(f'{name}: {label}')
if findings:
    print('\n'.join(findings))
    sys.exit(1)
print(f'Publication text screening passed for {count} files; binary and manual review remain separate checks.')
