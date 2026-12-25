# A made-up AMP behind a made-up Cloudflare. Usage: fake-panel.py PORT LOGFILE
import datetime, json, sys, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

ids = ['11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222', '33333333-3333-3333-3333-333333333333']
names = ['All The Mods 10', 'My Game \u0416', 'SkyFactory 4']
status = {ids[0]: 25, ids[1]: 0, ids[2]: 0}
mode = {'v': ''}
song = {'online': True, 'title': 'Bad Boys', 'paused': False, 'queued': 3}

def log(text):
    for _ in range(50):
        try:
            with open(sys.argv[2], 'a') as f: f.write(text + '\n')
            return
        except PermissionError: time.sleep(0.02)   # the test is just reading it

class H(BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def say(self, code, body, kind='application/json', **h):
        b = (body if isinstance(body, str) else json.dumps(body, ensure_ascii=False)).encode()
        self.send_response(code)
        self.send_header('Content-Type', kind)
        self.send_header('Content-Length', str(len(b)))
        for k, v in h.items(): self.send_header(k, v)
        self.end_headers()
        self.wfile.write(b)

    def ok(self):
        if self.path.startswith('/mode/'): mode['v'] = self.path[6:]; self.say(200, {}); return False
        if self.path.startswith('/elsewhere'): log('LEAK'); self.say(200, {}); return False
        if mode['v'] == 'down': self.say(502, '<html>', 'text/html'); return False
        if self.headers.get('CF-Access-Client-Id') != 'id' or self.headers.get('CF-Access-Client-Secret') != 'secret':
            self.say(302, '', 'text/html', Location='/elsewhere'); return False
        if self.headers.get('Authorization') != 'Bearer amp': self.say(401, {}); return False
        return True

    def do_GET(self):
        if self.path in ('/', '/app'):   # the owner's Worker: public, so no keys may come along
            if self.headers.get('Authorization') or self.headers.get('CF-Access-Client-Secret') or self.headers.get('X-Access-Secret'): log('LEAK')
            return self.say(200, {'version': 1 if mode['v'] != 'new' else 99} if self.path == '/app' else song)
        if not self.ok(): return
        p = self.path.split('?')[0].split('/')
        if len(p) == 3: return self.say(200, [{'id': i, 'displayName': n, 'suspended': n == 'SkyFactory 4'} for i, n in zip(ids, names)])
        if p[4] == 'state': return self.say(200, {'status': status[p[3]]})
        if p[4] == 'users': return self.say(200, [{'name': 'Alex'}, {'name': ''}])
        if p[4] == 'console':
            now = datetime.datetime.now(datetime.timezone.utc)
            line = lambda text, ago: {'text': text, 'kind': 'line', 'timestamp': (now - datetime.timedelta(minutes=ago)).isoformat()}
            lag = "Can't keep up! Is the server overloaded? Running %dms or 9 ticks behind"
            return self.say(200, {'lines': [line(lag % 9000, 30), line(lag % 2100, 5), line(lag % 14300, 1)] + ([line('<Bob> FAILED TO BIND TO PORT', 1), line('java.lang.OutOfMemoryError: Java heap space', 1)] if status[p[3]] == 0 else [])})
        self.say(200, [{'activeUsers': 1, 'maxUsers': 10, 'memoryMb': 8898, 'cpuPercent': 1.6}])

    def do_POST(self):
        body = self.rfile.read(int(self.headers.get('Content-Length') or 0))
        if self.path == '/command':
            c = json.loads(body); log('music ' + c['do'] + ' ' + str(self.headers.get('X-Access-Secret') == 'secret' and self.headers.get('Authorization') == 'Bearer amp'))
            if mode['v'] == 'readonly': return self.say(401, {})
            if c['title'] == song['title']: song.update({'title': 'Next song', 'queued': 0} if c['do'] == 'skip' else {'paused': c['do'] == 'pause'})
            return self.say(200, {'ok': True})
        if not self.ok(): return
        if mode['v'] == 'readonly': return self.say(403, {})
        p = self.path.split('/')
        log(p[4] + ' ' + p[3][0] + (' ' + json.loads(body)['command'] if p[4] == 'console' else ''))
        if p[4] == 'console': return self.say(200, {})
        status[p[3]] = 0 if p[4] == 'stop' else 25
        self.say(200, '')

ThreadingHTTPServer(('127.0.0.1', int(sys.argv[1])), H).serve_forever()
