"""COM loopback with continuous CH32H417 SDI reads through the SAME probe."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import json
import subprocess
import tempfile
import threading
import time
from serial_loopback import serial, comports, RATES, run

DIST = Path(__file__).resolve().parents[2]/'dist'
TCL = """
gdb port disabled
telnet port disabled
tcl port disabled
init
wch_chip_id
set good 0
set bad 0
while {![file exists stop]} {
    for {set i 0} {$i<32} {incr i} {
        set id [ch32h417.cpu0 riscv dmi_read 0x7c]
        set status [ch32h417.cpu0 riscv dmi_read 0x11]
        if {$id != 0x11678403 || ($status & 0xf0f) != 0xc02} { incr bad } else { incr good }
    }
    echo "DMI $good $bad"
}
wch_chip_id
echo [targets]
shutdown
"""

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('port')
    parser.add_argument('--id',required=True)
    parser.add_argument('--json',type=Path,required=True)
    parser.add_argument('--long',action='store_true')
    args=parser.parse_args()
    if not any(p.device.lower()==args.port.lower() and p.serial_number==args.id and
               (p.vid,p.pid)==(0x1209,1) for p in comports()) or not all(c in 'ABCDEF0123456789' for c in args.id):
        parser.error('Port / probe mismatch')
    stat={'probe':args.id,'port':args.port,'format':'8N1','results':[],
          'good_pairs':0,'bad_pairs':0,'chip_reads':0,'running':0,'errors':[]}
    ready=threading.Event()
    def monitor(proc):
        for raw in proc.stdout:
            line=raw.strip()
            if not ready.is_set() and not line.startswith('Info :'): print(line,flush=True)
            if line.startswith('DMI '):
                _,ok,bad=line.split()
                stat['good_pairs'],stat['bad_pairs']=int(ok),int(bad)
                ready.set()
            elif '0x1ffff704: 4172052d' in line.lower():
                stat['chip_reads']+=1
            elif 'ch32h417.cpu' in line and line.endswith('running'):
                stat['running']+=1
            elif line.startswith('Error:'):
                stat['errors'].append(line)
    with tempfile.TemporaryDirectory() as tmp:
        wd=Path(tmp)
        (wd/'concurrent.tcl').write_text(TCL,encoding='ascii')
        proc=subprocess.Popen([str(DIST/'OpenOCD/openocd.exe'),'-f',(DIST/'wch-sdi.cfg').as_posix(),
                               '-c','adapter serial '+args.id,'-f','concurrent.tcl'],cwd=wd,
                              stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,errors='replace')
        reader=threading.Thread(target=monitor,args=(proc,),daemon=True)
        reader.start()
        try:
            for i in range(100):
                if ready.wait(.1) or proc.poll() is not None: break
            if not ready.is_set() or not stat['chip_reads']:
                raise RuntimeError('Expected CH32H417WEU not detected: '+str(stat['errors'][:3]))
            rates=[921600,1500000,2000000,2500000,3000000] if args.long else RATES
            with serial.Serial(args.port,115200,timeout=.05) as port, ThreadPoolExecutor(1) as pool:
                try:
                    for rate in rates:
                        if proc.poll() is not None: raise RuntimeError('OpenOCD stopped')
                        before=stat['good_pairs']
                        n=262144 if args.long else max(128,min(65536,rate//40))
                        r=run(port,pool,rate,3,n)
                        r['dmi_pairs']=stat['good_pairs']-before
                        stat['results'].append(r)
                        print(rate,r['tx'],r['rx'],r['failed_rounds'],r['dmi_pairs'],flush=True)
                finally:
                    port.baudrate=115200
        finally:
            (wd/'stop').touch()
            try: proc.wait(timeout=8)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()
            reader.join(2)
            stat['exit']=proc.returncode
            args.json.write_text(json.dumps(stat,indent=2),encoding='utf-8')
            print({k:v for k,v in stat.items() if k!='results'})
    return int(bool(stat['exit'] or stat['errors'] or stat['chip_reads']!=2 or stat['running']!=2 or
                    stat['bad_pairs'] or any(r['failed_rounds'] or not r['dmi_pairs'] for r in stat['results'])))

if __name__=='__main__':
    raise SystemExit(main())
