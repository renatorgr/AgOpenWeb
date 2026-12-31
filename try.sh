# Each start: is the app's process alive and its page served after 40 s?
mkdir -p out
P=com.agopenweb.android.fork
D=/storage/emulated/0/Android/data/$P/files/AgOpenWeb
adb root; sleep 3; adb wait-for-device
adb install -r app.apk
adb shell pm grant $P android.permission.POST_NOTIFICATIONS
adb forward tcp:5599 tcp:5174
start() {
  adb logcat -c
  adb shell am start -W -n $(adb shell cmd package resolve-activity --brief $P | tail -1 | tr -d '\r') | tail -2
  sleep 40
  PID=$(adb shell pidof $P | tr -d '\r')
  PAGE=$(curl -s -o /dev/null -m 5 -w '%{http_code}' http://127.0.0.1:5599/ || true)
  adb logcat -d > out/logcat-$1.txt
  adb exec-out screencap -p > out/screen-$1.png
  echo "RESULT $1: process ${PID:-GONE}, page $PAGE, deaths $(grep -cE "Process $P \(pid [0-9]+\) has died|Force finishing activity" out/logcat-$1.txt)" | tee -a out/result.txt
  grep -hE "FATAL|DllNotFound|dlopen failed.*isoshim|VT link|VT could|Unhandled" out/logcat-$1.txt | cut -c1-260 | head -6
  adb shell tail -c 4000 $D/../logcat.txt 2>/dev/null | head -2
  python3 vtstate.py $1 || true
}
stop() { adb shell am force-stop $P; sleep 2; }
set_vt() {  # adapter, gateway
  adb pull $D/appsettings.json s.json >/dev/null
  python3 - "$1" "$2" <<'PY'
import json, sys
s = json.load(open('s.json', encoding='utf-8-sig'))
def put(name, v):
    k = next((k for k in s if k.lower() == name.lower()), name)
    s[k] = v
put('VtAdapter', sys.argv[1]); put('VtGateway', sys.argv[2])
json.dump(s, open('s.json', 'w'))
PY
  U=$(adb shell stat -c %u:%g $D/appsettings.json | tr -d '\r')
  adb push s.json $D/appsettings.json >/dev/null
  adb shell chown $U $D/appsettings.json
  adb shell grep -o '"VtAdapter":[^,]*' $D/appsettings.json
}
start 1-fresh; adb shell ls -la $D | tee out/files.txt
sleep 5; stop
set_vt usb:16d0:117e ""; start 2-adapter-not-there; stop
start 3-adapter-again; stop
set_vt "" ""; start 4-none; stop
set_vt "" 10.0.2.2:2323; start 5-gateway; stop
