"""Exercise the local public slice. Start Course.Web before running this check."""
from html.parser import HTMLParser
import json
import html
from pathlib import Path
import urllib.request
import urllib.error
import urllib.parse

base = 'http://localhost:5296'
root = Path(__file__).resolve().parents[1]
out = root / '.local/http-check'
out.mkdir(parents=True, exist_ok=True)
class Links(HTMLParser):
    def __init__(self):
        super().__init__()
        self.urls = []
        self.inputs = {}
    def handle_starttag(self, tag, attrs):
        data = dict(attrs)
        if tag == 'input' and 'id' in data:
            self.inputs[data['id']] = data.get('value', '')
        if tag in {'a', 'link', 'script'}:
            value = data.get('href') or data.get('src')
            if value and not value.startswith('#'):
                self.urls.append(value)

def get(path, host=None):
    request = urllib.request.Request(base + path, headers={'Host': host} if host else {})
    try:
        with urllib.request.urlopen(request, timeout=15) as result:
            return result.status, result.headers, result.read()
    except urllib.error.HTTPError as error:
        return error.code, error.headers, error.read()

paths = ['/', '/news', '/news?page=2', '/news?q=%D8%A7%D8%B5%D9%84%D8%A7%D8%AD%DB%8C%D9%87',
         '/news/10000000-0000-0000-0000-000000000001', '/fund-documents/FundCharter',
         '/fund-documents/FundRegulations']
checked = set()
for index, path in enumerate(paths):
    status, headers, body = get(path)
    assert status == 200, (path, status)
    assert headers['X-Content-Type-Options'] == 'nosniff'
    assert 'frame-ancestors' in headers['Content-Security-Policy']
    assert b'System.InvalidOperationException' not in body
    text = body.decode('utf-8')
    (out / f'page-{index}.html').write_text(text, encoding='utf-8')
    links = Links()
    links.feed(text)
    if path.startswith('/news?q='):
        assert links.inputs['news-search'] == urllib.parse.parse_qs(urllib.parse.urlsplit(path).query)['q'][0]
    for url in links.urls:
        assert not url.startswith(('http:', 'https:', '//')), url
        if not url.startswith('/'):
            url = '/' + url
        if url in checked:
            continue
        checked.add(url)
        result, _, _ = get(url)
        assert result == 200, (url, result)
for kind in ['FundCharter', 'FundRegulations']:
    status, headers, body = get('/documents/' + kind)
    assert status == 200 and body.startswith(b'%PDF-')
    assert 'application/pdf' in headers['Content-Type']
    assert 'attachment' in headers['Content-Disposition']
    (out / (kind + '.pdf')).write_bytes(body)
assert get('/documents/Unknown')[0] == 404
assert get('/Data/public-content.json')[0] == 404
assert get('/data/public-content.json')[0] == 404
assert get('/Data/accounts.json')[0] == 404
assert get('/data/accounts.json')[0] == 404
assert get('/Data/members.json')[0] == 404
assert get('/data/members.json')[0] == 404
assert get('/data/shares.json')[0] == 404
assert get('/Data/shares.json')[0] == 404
assert get('/data/contributions.json')[0] == 404
assert get('/Data/contributions.json')[0] == 404
assert get('/data/loans.json')[0] == 404
assert get('/Data/loans.json')[0] == 404
assert get('/not-an-existing-page')[0] == 404
assert get('/', 'untrusted.invalid')[0] == 400

login = html.unescape(get('/Account/Login')[2].decode('utf-8'))
login_fields = Links()
login_fields.feed(login)
assert 'login-username' in login_fields.inputs and 'نام کاربری نمونه' in login
assert 'maxlength="32"' in login
home = html.unescape(get('/')[2].decode('utf-8'))
assert 'ورود با نام کاربری' in home
draft = html.unescape(get('/news/10000000-0000-0000-0000-000000000006')[2].decode('utf-8'))
assert 'این متن نباید در فهرست عمومی' not in draft
protected_paths = ['/super-admin/users', '/super-admin', '/admin', '/financial-admin', '/employee', '/Account/Manage/ChangePassword', '/Account/Manage/AcceptFundDocuments',
    '/admin/employees', '/admin/employees/new', '/admin/employees/import', '/employee/profile',
    '/admin/employees/40000000-0000-0000-0000-000000000004', '/admin/employees/40000000-0000-0000-0000-000000000004/edit',
    '/admin/membership-eligibility', '/financial-admin/opening-balance-proposals', '/employee/monthly-share',
    '/admin/monthly-share-options', '/financial-admin/monthly-share-requests',
    '/financial-admin/monthly-share-requests/70000000-0000-0000-0000-000000000001',
    '/financial-admin/monthly-processing','/financial-admin/monthly-contributions','/financial-admin/late-contributions','/employee/contributions',
    '/admin/loan-policy','/employee/loans','/employee/loans/80000000-0000-0000-0000-000000000001',
    '/admin/loan-requests','/admin/loan-requests/80000000-0000-0000-0000-000000000001',
    '/financial-admin/loan-disbursements','/employee/operational-loans','/employee/operational-loans/90000000-0000-0000-0000-000000000001',
    '/financial-admin/loans/90000000-0000-0000-0000-000000000001']
for path in protected_paths:
    status, _, body = get(path)
    text = html.unescape(body.decode('utf-8'))
    assert status == 200 and 'دسترسی به صفحه' in text
    assert 'finance.demo' not in text and 'account-search' not in text
print(json.dumps({'pages':len(paths),'unique_navigation_and_asset_targets':len(checked),
    'pdf_downloads':2,'private_data_and_invalid_routes':'blocked','anonymous_protected_pages':len(protected_paths),'untrusted_host':'blocked'}))
