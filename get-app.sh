set -euo pipefail
mkdir -p out
curl -sSfL -o app.apk https://github.com/renatorgr/AgOpenWeb/releases/download/beta/agopenweb-android.apk
sha256sum app.apk
