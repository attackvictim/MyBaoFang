# Security notes

This document describes the security model of this custom UV-5RM firmware, the
hardening applied in this repository, and the risks that remain. It is not a
claim that the radio is a secure or authenticated communications device.

## Threat model

The review considered three trust boundaries:

1. **Over the air.** An untrusted station can transmit arbitrary RF, DTMF and
   data packets on the tuned frequency.
2. **Programming cable.** Anyone with physical access to the K-plug serial
   cable can enter the custom CPS session or the stock bootloader.
3. **Add-on apps and backup files.** `.app` packages contain native ARM code,
   and a `.uv5rm` backup can carry those packages to another radio.

There is no OTA firmware-update mechanism. Normal receive, DTMF and ANI do not
write firmware or settings. The TEXT app is the only installed app that parses
message data received over RF.

## Hardening implemented

### External-flash address bounds

The 16 Mbit NOR flash ignores address bits above its 2 MiB capacity. Before the
fix, an add-on app could pass an address such as `0x20F000` through the app API;
the chip would wrap it to `0x00F000`, which holds factory calibration.

The app `nor_read`, `nor_write` and `nor_erase_sector` APIs now accept only the
dedicated app-data region from `OVERLAY_DATA_ADDR` through `FLASH_SIZE`.
Arithmetic is checked before access, and erase requests are checked as complete
4 KiB sectors. This also prevents an app using the supported API from modifying
its own or another app's executable slot.

Relevant code: `UV-5RM Custom Firmware/firmware-source/src/app/overlay.rs`
and `UV-5RM Custom Firmware/firmware-source/src/flash_map.rs`.

### App-loader validation

Segment offset plus image length is checked for integer overflow and against the
32 KiB slot. The entry point, with the Thumb bit ignored, must lie inside the
loaded image before it is converted to a function pointer. Segment CRC and ABI
build-hash checks remain mandatory.

Relevant code: `UV-5RM Custom Firmware/firmware-source/src/app/overlay.rs`.

### Firmware flasher validation

`UV-5RM Custom Firmware/source-changes/flash_bf.py` no longer relies on Python `assert` statements for
safety checks. It requires a hexadecimal SHA-256 prefix of at least 16 digits,
validates the `.BF` layout and length, and validates the stack and reset vectors
before opening the serial port. These checks remain active even if Python is run
with optimization enabled.

The Python CPS installers now use the same explicit validation style for boot
logos and add-on apps. App writes are read back in full and compared before an
installation is reported as successful.

The `.BF` release wrapper also keeps its factory-image, vector-table, size and
encryption checks enabled when Python optimization is used.

### Boot Customizer backup and restore

The Boot Customizer now:

- bounds every ZIP entry before decompression;
- rejects duplicate critical entries;
- validates app package structure, segment sizes, non-overlap, entry points and
  CRC-32 before an imported backup can install apps;
- checks CPS command and address fields in replies and rejects oversized frames;
- warns that restored add-on apps are native code;
- saves the radio's 4 KiB factory-calibration region in backups, but never
  restores it automatically or copies it to another radio.

Calibration is radio-specific. Keep each radio's backup private and labelled.

## Residual risks

### TEXT has no authentication

TEXT packets use a checksum for corruption detection, not a cryptographic
signature. A station that knows the protocol can forge messages or delivery
acknowledgements. Do not use TEXT for safety-critical commands or status.

TEXT also automatically acknowledges valid packets while the app is open. An
attacker on the same frequency can provoke repeated transmissions, consume
battery and fill the 256-message history. `TXINH`, the configured transmit band
plan and the normal transmit checks still apply. Message authentication and
reply rate limiting are future work.

### Physical access is trusted

The custom CPS handshake and the stock bootloader have no password or user
confirmation. A person or malicious accessory with cable access can rewrite
settings, apps or firmware. The bootloader's `.BF` scrambling is not a digital
signature. Keep the programming jack and cable physically controlled.

### Add-on apps are native trusted code

Apps execute native ARM code in the same address space as the firmware. The API
bounds prevent accidental flash damage through supported calls, but they are not
a hardware sandbox. Install apps only from source you trust. A malicious native
app may bypass the API and access peripherals or memory directly.

### Radio traffic is not private

Voice, DTMF, ANI and TEXT traffic is not encrypted. The TEXT log and settings can
also be read by anyone with cable access.

## Verification performed

- Release builds succeed for both the standard and `bk4819` variants.
- Every shipped app segment's entry point lies inside its image.
- Boundary cases covering the last valid flash sector, end-of-chip straddles,
  integer overflow and the old wraparound calibration address were exercised.
- The Boot Customizer builds without warnings; valid backups and app packages
  round-trip, while malformed sizes, duplicate entries, bad CRCs and invalid
  app entry points are rejected.
- The BK4819 build was previously flashed to one radio and its channels,
  settings, calibration, boot image and nine apps read back unchanged. The
  additional app-data-region and host-file hardening in this review has been
  build-tested but not yet flashed.

## Reporting a security issue

Do not include calibration dumps, channel lists, callsigns, coordinates or other
private radio data in a public issue. Report the smallest reproducible input and
the affected source revision. For an RF issue, include whether it requires the
TEXT app to be open and whether it causes receive-only behavior, transmission,
settings changes or a crash.
