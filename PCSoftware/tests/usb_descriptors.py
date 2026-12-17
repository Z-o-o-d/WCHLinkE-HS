"""Read the public LinkE-HS USB strings. Requires pyusb and libusb-package."""
import argparse
from pathlib import Path

import libusb_package
import usb.util


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--id', required=True, help='USB serial number')
    parser.add_argument('--version', help='Expected firmware version (default: local VERSION)')
    args = parser.parse_args()
    devices = libusb_package.find(find_all=True, idVendor=0x1209, idProduct=1)
    dev = next((d for d in devices if d.serial_number == args.id), None)
    if dev is None:
        parser.error('No matching LinkE-HS')

    version = args.version or (Path(__file__).resolve().parents[2] / 'WCHLink-Mul/VERSION').read_text().strip()
    label = version if version.startswith('local') else 'v' + version
    cfg = dev[0]
    fields = [
        ('iManufacturer', dev.iManufacturer, f'LinkE-HS {label} | Docs: https://github.com/Z-o-o-d/WCHLinkE-HS'),
        ('iProduct', dev.iProduct, 'LinkE-HS CMSIS-DAP'),
        ('iSerialNumber', dev.iSerialNumber, args.id),
        ('iConfiguration', cfg.iConfiguration, 'CMSIS-DAP v2 / SWD / JTAG / WCH-SDI / UART / HID Power + RST'),
        ('iInterface[0]', cfg[(0, 0)].iInterface, 'CMSIS-DAP v2'),
        ('iInterface[1]', cfg[(1, 0)].iInterface, 'LinkE-HS Power'),
    ]
    for name, index, expected in fields:
        value = usb.util.get_string(dev, index)
        print(name, value)
        if value != expected:
            raise ValueError(f'Unexpected {name}, expected {expected!r}')
        encoded = expected.encode('utf-16-le')
        descriptor = bytes([len(encoded) + 2, 3]) + encoded
        # Check a length probe, one EP0 packet and the complete response.
        for size in (2, 64, 255):
            data = dev.ctrl_transfer(0x80, 6, 0x300 | index, 0x409, size)
            if data.tobytes() != descriptor[:size]:
                raise ValueError(f'Invalid {name} at wLength={size}')
    dev.write(0x01, bytes([0, 9]), timeout=1000)
    response = dev.read(0x81, 512, timeout=1000).tobytes()
    expected = version.encode('ascii') + b'\0'
    if response[:2 + len(expected)] != bytes([0, len(expected)]) + expected:
        raise ValueError(f'Unexpected DAP_Info 0x09: {response[:24]!r}')
    print('DAP_Info 0x09', version)


if __name__ == '__main__':
    main()
