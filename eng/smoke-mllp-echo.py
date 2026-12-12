# Sends one synthetic message to samples/MllpEcho and checks the ACK. Usage: python3 eng/smoke-mllp-echo.py <port>
import socket, sys, time
port = int(sys.argv[1])
msg = "MSH|^~\\&|LAB|LABFAC|EPR|HOSP|20240502083000||ORU^R01|SMOKE001|P|2.3\rPID|1||200002^^^LAB^MR||SAMPLE^JORDAN||19750615|F\r"
for attempt in range(60):
    try:
        s = socket.create_connection(("127.0.0.1", port), timeout=5)
        break
    except OSError:
        time.sleep(1)
else:
    sys.exit("listener did not start")
s.sendall(b"\x0b" + msg.encode() + b"\x1c\r")
data = b""
while b"\x1c" not in data:
    chunk = s.recv(4096)
    if not chunk:
        sys.exit("connection closed before ACK")
    data += chunk
ack = data[data.index(b"\x0b") + 1:data.index(b"\x1c")].decode()
print(ack.replace("\r", "\n"))
if "MSA|AA|SMOKE001" not in ack:
    sys.exit("unexpected ACK")
