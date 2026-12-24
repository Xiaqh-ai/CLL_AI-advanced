# Pico 2 W receiver (connected to the classroom PC by USB).
#
# Creates a WiFi access point, then waits for the remote Pico to connect and
# send commands over TCP.  The remote sends "PING" every 2 seconds and the
# receiver replies "PONG"; a "KILL" command is acknowledged with "OK", causes
# "SAFETY_KILL" on the USB serial port (the PC listener then kills ClassIsland),
# and the receiver returns to the waiting state for the next signal.
#
# If no heartbeat/command arrives for LINK_TIMEOUT_MS, the receiver treats the
# old connection as stale (e.g. the sender lost power or rebooted), closes it,
# refreshes the access point / listening socket and automatically re-enters the
# pairing/waiting stage for the sender to connect again.
#
# No internet/router is required.

import sys
import time
import socket
import machine
import network

SSID = "PicoSafety-Rx"
KEY = "PicoSafety2026"
PORT = 5000
MAX_CMD = 64
LINK_TIMEOUT_MS = 6000      # 3 missed PINGs (remote PINGs every 2 s)
RECV_POLL_SECONDS = 1.0     # small recv timeout so we can check the heartbeat
COMMANDS = {
    "KILL": ("SAFETY_KILL", 3),                      # all ClassIsland processes
    "EDGE_OFF": ("SAFETY_EDGE_OFF", 2),              # foreground Edge processes
    "START_CLASSISLAND": ("SAFETY_START_CLASSISLAND", 1),  # start ClassIsland
}

try:
    led = machine.Pin("LED", machine.Pin.OUT)
except Exception:
    led = None


def log(message):
    print(message)
    try:
        sys.stdout.flush()
    except Exception:
        pass


def blink(times=2, on=0.08, gap=0.08):
    if led is None:
        return
    for _ in range(times):
        led.value(1)
        time.sleep(on)
        led.value(0)
        time.sleep(gap)


def start_ap():
    ap = network.WLAN(network.AP_IF)
    ap.active(True)
    ap.config(ssid=SSID, key=KEY)
    time.sleep(0.5)
    log("SAFETY_RX_READY ssid=" + SSID + " ip=" + str(ap.ifconfig()[0]))
    return ap


def refresh_ap():
    """Re-assert the AP while (re)entering the pairing stage."""
    try:
        ap = network.WLAN(network.AP_IF)
        ap.active(True)
        ap.config(ssid=SSID, key=KEY)
        time.sleep(0.2)
    except Exception as exc:
        log("SAFETY_RX_AP_REFRESH_ERROR " + repr(exc))


def make_server():
    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    server.bind(("0.0.0.0", PORT))
    server.listen(2)
    server.settimeout(1.0)
    return server


def main():
    start_ap()
    server = make_server()
    log("SAFETY_RX_LISTENING port=" + str(PORT))
    log("SAFETY_RX_PAIRING waiting_for_sender")
    blink(2, 0.1, 0.1)

    pair_phase = 0
    while True:
        # ---- Pairing / waiting for a sender connection ----
        conn = None
        addr = None
        while conn is None:
            try:
                conn, addr = server.accept()
            except OSError:
                # Slow blink while waiting for a sender to connect.
                pair_phase = 1 - pair_phase
                if led is not None:
                    led.value(pair_phase)
                continue
            except Exception as exc:
                log("SAFETY_RX_ACCEPT_ERROR " + repr(exc))
                time.sleep(0.5)
                continue

        log("SAFETY_RX_ACCEPT " + str(addr))
        if led is not None:
            led.value(1)
        log("SAFETY_RX_WAITING")

        # ---- Connected: wait for PING/KILL, enforce heartbeat timeout ----
        timed_out = False
        last_rx = time.ticks_ms()
        buffer = b""
        try:
            conn.settimeout(RECV_POLL_SECONDS)
            while True:
                try:
                    chunk = conn.recv(32)
                except OSError as exc:
                    err = exc.args[0] if exc.args else 0
                    if err in (11, 110):  # EAGAIN / ETIMEDOUT from recv timeout
                        if time.ticks_diff(time.ticks_ms(), last_rx) >= LINK_TIMEOUT_MS:
                            timed_out = True
                            log("SAFETY_RX_HEARTBEAT_TIMEOUT no_signal_ms=" + str(LINK_TIMEOUT_MS))
                            break
                        continue
                    log("SAFETY_RX_RECV_ERROR " + repr(exc))
                    break
                except Exception as exc:
                    log("SAFETY_RX_RECV_ERROR " + repr(exc))
                    break

                if not chunk:
                    log("SAFETY_RX_PEER_CLOSED")
                    break

                # Any data (PING, KILL, ...) proves the sender is alive.
                last_rx = time.ticks_ms()
                buffer += chunk
                if len(buffer) > 256:
                    buffer = buffer[-64:]
                while b"\n" in buffer:
                    line, buffer = buffer.split(b"\n", 1)
                    text = line.decode("utf-8", "ignore").strip()
                    if not text:
                        continue
                    if text.upper().startswith("PING"):
                        # Heartbeat: reply PONG, do not log every PING.
                        try:
                            conn.sendall(b"PONG\n")
                        except Exception:
                            pass
                        continue
                    log("SAFETY_RX_CLIENT " + str(addr) + " " + text)
                    command = text.upper().split()[0]
                    spec = COMMANDS.get(command)
                    if spec is not None:
                        signal, blinks = spec
                        log(signal)
                        try:
                            conn.sendall(b"OK\n")
                        except Exception:
                            pass
                        blink(blinks, 0.12, 0.08)
                        # Signal handled.  Do NOT reset/power off or close the
                        # connection: restore the "connected/waiting" LED and
                        # keep reading this connection for the next command.
                        if led is not None:
                            led.value(1)
                        log("SAFETY_RX_WAITING")
                        last_rx = time.ticks_ms()
                    else:
                        try:
                            conn.sendall(b"UNKNOWN\n")
                        except Exception:
                            pass
        except Exception as exc:
            log("SAFETY_RX_CONN_ERROR " + repr(exc))
        finally:
            try:
                conn.close()
            except Exception:
                pass
            if led is not None:
                led.value(0)
            log("SAFETY_RX_CLOSED " + str(addr))

        # ---- Back to pairing/waiting for the next sender connection ----
        if timed_out:
            # Sender is gone (power loss / reboot) or the socket is stale:
            # drop the old listening socket and AP association, then rebuild
            # both so the sender gets a clean pairing/listening endpoint.
            try:
                server.close()
            except Exception:
                pass
            refresh_ap()
            server = make_server()
            log("SAFETY_RX_PAIRING after_heartbeat_timeout")
        else:
            log("SAFETY_RX_PAIRING waiting_for_sender")
        pair_phase = 0


try:
    main()
except Exception as exc:
    log("SAFETY_RX_FATAL " + repr(exc))
    blink(10, 0.2, 0.2)
