"""LinkE-HS TX-RX loopback, 8N1. Disconnect the target UART before starting."""
import argparse
import json
import random
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import serial
from serial.tools.list_ports import comports

RATES = [1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200, 230400, 460800,
         500000, 921600, 1000000, 1500000, 2000000, 2500000, 3000000]


def receive(port, size, deadline):
    data = bytearray()
    while len(data) < size and time.monotonic() < deadline:
        data.extend(port.read(min(size-len(data), 4096)))
    return data


def run(port, pool, rate, loops, size):
    port.baudrate = rate
    time.sleep(.08)
    port.reset_input_buffer()
    rng = random.Random(rate)
    result = dict(baud=rate, rounds=loops, size=size, tx=0, rx=0, bad=0, missing=0,
                  extra=0, failed_rounds=0, seconds=0)
    for i in range(loops):
        payload = bytes([0x00, 0xff, 0x55, 0xaa, i & 255, 0x11, 0x13, 0x7f]) + rng.randbytes(size-8)
        expected = size * 10 / rate
        port.write_timeout = 2 + expected*2
        start = time.monotonic()
        read = pool.submit(receive, port, size, start+expected*2+1)
        sent = port.write(payload)
        rx = read.result()
        result['seconds'] += time.monotonic()-start
        time.sleep(max(.025, 24/rate))
        rx.extend(port.read_all())
        result['tx'] += sent
        result['rx'] += len(rx)
        result['missing'] += max(0, size-len(rx))
        result['extra'] += max(0, len(rx)-size)
        if sent != size or rx != payload:
            result['bad'] += sum(a != b for a,b in zip(rx,payload))
            result['failed_rounds'] += 1
    result['seconds'] = round(result['seconds'],4)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('port')
    parser.add_argument('--id',required=True,help='USB serial number')
    parser.add_argument('--rates',type=int,nargs='+',default=RATES)
    parser.add_argument('--rounds',type=int,default=3)
    parser.add_argument('--size',type=int)
    parser.add_argument('--json',type=Path)
    args=parser.parse_args()
    if not any(p.device.lower()==args.port.lower() and (p.vid,p.pid)==(0x1209,1)
               and p.serial_number==args.id for p in comports()):
        parser.error('Port / probe mismatch')
    if (args.size is not None and args.size < 8) or args.rounds < 1 or not all(1200<=r<=3000000 for r in args.rates):
        parser.error('Check rates, rounds and size')
    results=[]
    with serial.Serial(args.port,115200,timeout=.05) as port, ThreadPoolExecutor(1) as pool:
        try:
            for rate in args.rates:
                size=args.size or max(128,min(65536,rate//40))
                try:
                    r=run(port,pool,rate,args.rounds,size)
                except (serial.SerialException,OSError,ValueError) as exc:
                    r=dict(baud=rate,error=str(exc),failed_rounds=args.rounds)
                results.append(r)
                print('FAIL' if r['failed_rounds'] else 'PASS',r,flush=True)
                if args.json:
                    args.json.write_text(json.dumps(dict(probe=args.id,port=args.port,format='8N1',results=results),indent=2),encoding='utf-8')
        finally:
            if port.is_open:
                port.baudrate=115200
    return int(any(r['failed_rounds'] for r in results))


if __name__=='__main__':
    raise SystemExit(main())
