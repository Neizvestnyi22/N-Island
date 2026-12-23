# Прогретый Python: тяжёлые библиотеки уже в памяти, а каждый запуск — его копия. График строится за секунды, а не за полминуты.
# Просьбы приходят от nibox, который внутри отзывается на имя python3. Не подошло — он запускает обычный Python.
import os, sys, socket, select, signal, struct, time, gc, types, traceback, atexit, threading
import json, re, math, random, datetime, collections, itertools, functools, csv, io, pathlib, subprocess, decimal, statistics, urllib.request

WATCH = ('/usr/lib/python3.14/site-packages', '/usr/bin/python3')
def stamp(): return [os.stat(p).st_mtime_ns if os.path.exists(p) else 0 for p in WATCH]
born = stamp()
os.environ['MPLBACKEND'] = 'Agg'
try:
    import numpy, PIL.Image, PIL.ImageDraw, PIL.ImageFont, matplotlib.pyplot, matplotlib.backends.backend_agg
    f = matplotlib.pyplot.figure(); f.add_subplot().plot([1, 2]); f.canvas.draw(); matplotlib.pyplot.close('all')
except Exception:
    pass

def run(a):
    main = types.ModuleType('__main__'); main.__builtins__ = __builtins__; sys.modules['__main__'] = main
    if a and a[0] == '-c': sys.argv = ['-c'] + a[2:]; sys.path[0] = ''; src, name = a[1], '<string>'
    elif not a or a[0] == '-': sys.argv = a or ['']; sys.path[0] = ''; src, name = sys.stdin.buffer.read(), '<stdin>'
    else:
        sys.argv = a; name = a[0]
        try:
            with open(name, 'rb') as f: src = f.read()
        except OSError as e: print(f"python3: can't open file '{os.path.abspath(name)}': [Errno {e.errno}] {e.strerror}", file=sys.stderr); return 2
        sys.path[0] = os.path.dirname(os.path.abspath(name)); main.__file__ = name
    code = 0
    try: exec(compile(src, name, 'exec'), main.__dict__)
    except SystemExit as e:
        code = e.code
        if code is None: code = 0
        elif not isinstance(code, int): print(code, file=sys.stderr); code = 1
    except BaseException as e:
        code = 1; tb = e.__traceback__.tb_next
        if isinstance(e, SyntaxError) and tb is None: e = e.with_traceback(None)
        else: e = e.with_traceback(tb)
        sys.stdout.flush(); traceback.print_exception(e)
    try: threading._shutdown(); atexit._run_exitfuncs(); sys.stdout.flush(); sys.stderr.flush()
    except BaseException: pass
    return code & 255

def serve(c):
    signal.signal(signal.SIGCHLD, signal.SIG_DFL)
    b, fds = b'', []
    while len(b) < 4 or len(b) < 4 + struct.unpack('<I', b[:4])[0]:
        d, got, _, _ = socket.recv_fds(c, 1 << 16, 3); fds += got; b += d
        if not d: return
    cwd, args, env = (p.split(b'\0') for p in b[4:].split(b'\0\0', 2))
    pid = os.fork()
    if not pid:
        c.close(); os.setsid(); os.nice(-os.nice(0))
        for i, f in enumerate(fds): os.dup2(f, i); os.close(f)
        os.chdir(cwd[0]); os.environ.clear()
        for e in env:
            k, _, v = e.partition(b'=')
            if k: os.environb[k] = v
        os.environ.setdefault('MPLBACKEND', 'Agg'); time.tzset()
        if 'numpy' in sys.modules: numpy.random.seed()
        code = 1
        try: code = run([os.fsdecode(x) for x in args[1:]])
        finally: os._exit(code)
    c.sendall(b'k')
    p = os.pidfd_open(pid)
    if c in select.select([c, p], [], [])[0]:   # просивший исчез — его остановили
        try: os.killpg(pid, 15); select.select([p], [], [], .3); os.killpg(pid, 9)
        except OSError: pass
    c.sendall(struct.pack('<i', os.waitstatus_to_exitcode(os.waitpid(pid, 0)[1])))

AT = '/run/python'
os.makedirs('/run', exist_ok=True)
try: os.unlink(AT)
except OSError: pass
s = socket.socket(socket.AF_UNIX); s.bind(AT); os.chmod(AT, 0o600); s.listen(32)
signal.signal(signal.SIGCHLD, signal.SIG_IGN)
gc.collect(); gc.freeze()
while True:
    c, _ = s.accept()
    if stamp() != born: s.close(); os.unlink(AT); c.close(); os.execv('/usr/bin/python3', ['/usr/bin/python3', __file__])   # поставили новые библиотеки
    if os.fork(): c.close(); continue
    s.close()
    try: serve(c)
    except OSError: pass
    os._exit(0)
