# Pico 2 W remote (powered separately, not connected to the PC).
# On boot: join the receiver Pico's WiFi AP, connect to its TCP server, and
# wait for the onboard BOOTSEL button (or an optional external button on
# GP15 to GND).
#
# Click actions (the button uses BOOTSEL while the board is running):
#   1 click  -> "KILL"              (kill all ClassIsland processes)
#   2 clicks -> "EDGE_OFF"          (close foreground Edge browser processes)
#   3 clicks -> "START_CLASSISLAND" (start ClassIsland if not running)
# Clicks within MULTI_CLICK_WINDOW_MS of each other are counted together; the
# action is sent after the window expires with no further click.  Four or more
# rapid clicks are ignored.
#
# The remote sends a PING/PONG heartbeat every 2 seconds and requires an ACK
# for every command, so it automatically reconnects after the receiver reboots
# or its USB cable is re-plugged.
#
# Test hook: if a file named "trigger_now" exists in the remote's flash:
#   content "2" or "3"          -> simulate that many clicks (tests click logic)
#   content EDGE_OFF / START_CLASSISLAND / KILL -> send that command directly
#   empty / "1" / anything else -> send KILL once
# Remove trigger_now for normal button-only operation.

import sys
import os
import time
import socket
import machine
import network
import rp2

SSID = "PicoSafety-Rx"
KEY = "PicoSafety2026"
HOST = "192.168.4.1"
PORT = 5000
EXTERNAL_BUTTON_PIN = 15  # optional button between GP15 and GND (active low)
MULTI_CLICK_WINDOW_MS = 700
CLICK_COMMANDS = {1: "KILL", 2: "EDGE_OFF", 3: "START_CLASSISLAND"}

try:
    led = machine.Pin("LED", machine.Pin.OUT)
except Exception:
    led = None

try:
    external_button = machine.Pin(EXTERNAL_BUTTON_PIN, machine.Pin.IN, machine.Pin.PULL_UP)
except Exception:
    external_button = None

STA = None


def log(message):
    print(message)
    try:
        sys.stdout.flush()
    except Exception:
        pass


def blink(times=1, on=0.08, gap=0.08):
    if led is None:
        return
    for _ in range(times):
        led.value(1)
        time.sleep(on)
        led.value(0)
        time.sleep(gap)


def read_file(name):
    try:
        with open(name, "r") as handle:
            return handle.read()
    except OSError:
        return ""


def connect_wifi():
    global STA
    STA = network.WLAN(network.STA_IF)
    STA.active(True)
    try:
        network.WLAN(network.AP_IF).active(False)
    except Exception:
        pass

    while True:
        if not STA.isconnected():
            try:
                STA.connect(SSID, KEY)
            except Exception as exc:
                log("SAFETY_REMOTE_WIFI_CONNECT_ERROR " + repr(exc))
            for _ in range(20):
                if STA.isconnected():
                    break
                time.sleep(0.5)
        if STA.isconnected():
            log("SAFETY_REMOTE_WIFI " + str(STA.ifconfig()))
            return
        log("SAFETY_REMOTE_WIFI_RETRY")
        time.sleep(2)


def ensure_wifi():
    if STA is None or not STA.isconnected():
        connect_wifi()


def connect_server():
    attempts = 0
    while True:
        ensure_wifi()
        sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        try:
            sock.settimeout(3.0)
            sock.connect((HOST, PORT))
            log("SAFETY_REMOTE_CONNECTED " + HOST + ":" + str(PORT))
            return sock
        except Exception as exc:
            attempts += 1
            log("SAFETY_REMOTE_TCP_RETRY " + repr(exc))
            try:
                sock.close()
            except Exception:
                pass
            if attempts % 2 == 0:
                # The receiver may have rebooted its WiFi AP; force a fresh
                # association before continuing to retry TCP.
                try:
                    STA.disconnect()
                except Exception:
                    pass
                connect_wifi()
            time.sleep(2)


def read_response(sock, timeout=3.0):
    sock.settimeout(timeout)
    data = b""
    try:
        while len(data) < 128:
            chunk = sock.recv(32)
            if not chunk:
                return None
            data += chunk
            if b"\n" in data:
                return data.split(b"\n", 1)[0].decode("utf-8", "ignore").strip()
    except Exception as exc:
        log("SAFETY_REMOTE_RECV_ERROR " + repr(exc))
    return None


def send_command(sock, command):
    try:
        sock.sendall(command.encode() + b"\n")
    except Exception as exc:
        log("SAFETY_REMOTE_SEND_ERROR " + command + " " + repr(exc))
        return False
    response = read_response(sock, 5.0)
    log("SAFETY_REMOTE_ACK " + command + " -> " + repr(response))
    return response == "OK"


def send_ping(sock):
    try:
        sock.sendall(b"PING\n")
    except Exception as exc:
        log("SAFETY_REMOTE_PING_SEND_ERROR " + repr(exc))
        return False
    response = read_response(sock, 3.0)
    return response == "PONG"


def reconnect(sock):
    try:
        sock.close()
    except Exception:
        pass
    # After a receiver reboot the old WiFi association can look "connected"
    # while packets go nowhere.  Force a fresh association so recovery is
    # fast (a few seconds instead of waiting for TCP retries to time out).
    try:
        STA.disconnect()
    except Exception:
        pass
    time.sleep(0.2)
    ensure_wifi()
    return connect_server()


def is_button_pressed():
    try:
        if rp2.bootsel_button():
            return True
    except Exception:
        pass
    if external_button is not None:
        try:
            if external_button.value() == 0:
                return True
        except Exception:
            pass
    return False


def main():
    global STA
    connect_wifi()
    sock = connect_server()
    log("SAFETY_REMOTE_READY")
    blink(2, 0.1, 0.1)

    press_count = 0
    last_press_ms = 0
    was_pressed = False
    last_ping = time.ticks_ms()

    # Bench-test hook (no trigger_now file in normal use).
    trigger = read_file("trigger_now").strip().upper()
    if trigger:
        log("SAFETY_REMOTE_TEST_TRIGGER " + repr(trigger))
        if trigger in ("2", "3"):
            # Inject clicks into the normal click counter, spaced like real
            # double/triple clicks; the main loop then dispatches the action
            # after MULTI_CLICK_WINDOW_MS, exactly like physical clicks.
            for _ in range(int(trigger)):
                press_count += 1
                last_press_ms = time.ticks_ms()
                log("SAFETY_REMOTE_PRESS " + str(press_count) + " (test)")
                blink(1, 0.08, 0.08)
                time.sleep(0.18)
        else:
            command = trigger if trigger in ("KILL", "EDGE_OFF", "START_CLASSISLAND") else "KILL"
            if send_command(sock, command):
                blink(3, 0.12, 0.08)

    while True:
        try:
            pressed = is_button_pressed()
            if pressed and not was_pressed:
                press_count += 1
                last_press_ms = time.ticks_ms()
                log("SAFETY_REMOTE_PRESS " + str(press_count))
                blink(1, 0.06, 0.06)
            was_pressed = pressed

            now = time.ticks_ms()
            if press_count > 0 and time.ticks_diff(now, last_press_ms) >= MULTI_CLICK_WINDOW_MS:
                count = press_count
                press_count = 0
                command = CLICK_COMMANDS.get(count)
                log("SAFETY_REMOTE_CLICKS " + str(count) + " -> " + (command or "IGNORED"))
                if command is not None:
                    if not send_command(sock, command):
                        log("SAFETY_REMOTE_RECONNECT_AFTER_" + command)
                        sock = reconnect(sock)
                        if not send_command(sock, command):
                            log("SAFETY_REMOTE_ACTION_RETRY_FAILED " + command)

            now = time.ticks_ms()
            # Defer the heartbeat while a click sequence is being collected so
            # a blocking PING/PONG cannot swallow the next click.
            if press_count == 0 and time.ticks_diff(now, last_ping) >= 2000:
                last_ping = now
                if not send_ping(sock):
                    log("SAFETY_REMOTE_HEARTBEAT_LOST_RECONNECT")
                    sock = reconnect(sock)
                    last_ping = time.ticks_ms()
        except Exception as exc:
            log("SAFETY_REMOTE_LOOP_ERROR " + repr(exc))
            sock = reconnect(sock)
            last_ping = time.ticks_ms()
        time.sleep(0.05)


try:
    main()
except Exception as exc:
    log("SAFETY_REMOTE_FATAL " + repr(exc))
    blink(10, 0.2, 0.2)
