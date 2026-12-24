#!/bin/bash
# run.sh <server folder> <new run folder>
# Builds the live test, starts a headless server with it on a new world, and prints the results. It fails when a check fails.
# The server folder holds DedicatedServer64 and Content. It is only read, the server runs from a copy.
# The run folder must not exist yet. Everything the run makes goes into it.
#
# Optional variables:
#   CONTENT  a Content folder from somewhere else. It is only read
#   PLUGINS  a Magnetar config folder whose downloaded plugins are copied, instead of downloading them from GitHub again
#   IMAGE    another Magnetar image than the one below
[ $# -eq 2 ] || { sed -n 2,10p "$0"; exit 2; }
IMAGE="${IMAGE:-ghcr.io/cometworks/magnetar@sha256:1ef817c032245d124eb6249cef832fec6ecb8d9739716a98c58e1b6f6230ed37}" # 2.4.3.16
export MSYS_NO_PATHCONV=1
umask 077 # on Linux, nobody else on this computer reads the run folder

# Docker needs full paths, with a drive letter on Windows
full() { (cd "$1" && { pwd -W 2> /dev/null || pwd; }); }

HERE="$(full "$(dirname "$0")")"
CONTENT="${CONTENT:-$1/Content}"
for d in "$1/DedicatedServer64" "$CONTENT" ${PLUGINS:+"$PLUGINS"}; do [ -d "$d" ] || { echo "missing folder: $d"; exit 1; }; done
[ ! -e "$2" ] || { echo "$2 exists, the test needs a new folder"; exit 1; }
# mkdir fails when somebody else makes the folder first, so nobody else can own it
mkdir -p "$(dirname "$2")" && mkdir "$2" || exit 1
S="$(full "$1")"; R="$(full "$2")"; CONTENT="$(full "$CONTENT")"; C="easyweld-livetest-$$-$RANDOM"

dotnet build "$HERE" -c Release -nodeReuse:false -p:UseSharedCompilation=false --artifacts-path "$R/build" -p:Dedicated64="$S/DedicatedServer64" || { echo "the live test did not build"; exit 1; }
M="$R/data/Magnetar"; E="$R/data/src/EasyWeld"
prepare() {
  mkdir -p "$R/data/Instance/Mods/EasyWeldTestMod" "$M/Profiles" "$M/Sources" "$M/Local/LiveTest" "$E/ServerPlugin/Patches" || return 1
  # The server shows up on Steam. A client joins with the hash of the password, and this random one is only in the run folder.
  # printf is part of bash, so the hash is in no list of running programs either
  secret="<ServerPasswordSalt>$(head -c 16 /dev/urandom | base64)</ServerPasswordSalt><ServerPasswordHash>$(head -c 20 /dev/urandom | base64)</ServerPasswordHash>"
  { sed "/<\/MyConfigDedicated>/d" "$HERE/Server/SpaceEngineers-Dedicated.cfg" && printf '%s\n' "$secret" "</MyConfigDedicated>"; } > "$R/data/Instance/SpaceEngineers-Dedicated.cfg" &&
  cp "$HERE/Server/config.xml" "$M/" &&
  cp "$HERE/Server/Current.xml" "$M/Profiles/" &&
  cp "$HERE/Server/sources.xml" "$M/Sources/" &&
  cp "$R/build/bin/LiveTest/release/LiveTest.dll" "$M/Local/LiveTest/" &&
  cp -r "$HERE/TestMod/." "$R/data/Instance/Mods/EasyWeldTestMod/" &&
  cp "$HERE/../EasyWeld.xml" "$E/" &&
  cp "$HERE/../ServerPlugin/"*.cs "$E/ServerPlugin/" &&
  cp "$HERE/../ServerPlugin/Patches/"*.cs "$E/ServerPlugin/Patches/" || return 1
  # The server writes to its own folder
  cp -r "$S/DedicatedServer64" "$R/" || return 1
  # Magnetar asks GitHub for newer plugins, unless it did so in the last hours
  [ -z "$PLUGINS" ] || { cp -r "$PLUGINS/GitHub" "$M/" && cp -r "$PLUGINS/Sources/Hubs" "$M/Sources/" &&
    sed -i "s#<Branch>main</Branch>#&<LastCheck>$(date -u +%Y-%m-%dT%H:%M:%SZ)</LastCheck>#" "$M/Sources/sources.xml"; }
}
prepare || { echo "could not prepare $R"; exit 1; }

trap 'docker rm -f "$C" > /dev/null 2>&1' EXIT
trap 'echo "interrupted"; exit 130' HUP INT TERM

# On Linux the files the server makes belong to whoever runs this
user=()
[ "$(uname -s)" != Linux ] || user=(--user "$(id -u):$(id -g)" -e HOME=/tmp/home)
# The single quotes are meant: the container expands ~
# LiveTest only runs with EASYWELD_LIVETEST. The time limit is for when this script is killed, also when the server hangs
docker run -d --name "$C" --cpus 4 --memory 14g --pids-limit 4096 --cap-drop ALL --security-opt no-new-privileges "${user[@]}" -e EASYWELD_LIVETEST=1 -v "$R/DedicatedServer64:/ds/DedicatedServer64" -v "$CONTENT:/ds/Content:ro" -v "$R/data:/data" --entrypoint tini "$IMAGE" -- bash -c 'mkdir -p ~/.steam/sdk64; ln -sf /opt/steamcmd/linux64/steamclient.so ~/.steam/sdk64/steamclient.so; exec timeout -k 1m 15m /opt/magnetar/MagnetarInterim.bin -config /data/Magnetar -ds64 /ds/DedicatedServer64 -path /data/Instance' || { echo "the test server did not start"; exit 1; }

# Docker can fail to answer when it is busy. The log saved before is kept then
save_log() { docker logs "$C" > "$R/console.new" 2>&1 && mv "$R/console.new" "$R/console.log"; }

: > "$R/console.log"
end="the test did not finish within 10 minutes"
for _ in $(seq 1 120); do
  save_log
  grep -q "LIVETEST DONE" "$R/console.log" && { end=""; break; }
  # A failed answer says nothing about the server
  state="$(docker inspect -f '{{.State.Running}} exit code {{.State.ExitCode}}, out of memory {{.State.OOMKilled}}' "$C" 2>&1)" || { echo "$state"; sleep 5; continue; }
  [ "${state%% *}" = true ] || { end="the server stopped early, ${state#* }"; break; }
  sleep 5
done
docker stop -t 60 "$C" > /dev/null
save_log || echo "the end of the server's console could not be saved"

grep -E "LIVETEST" "$R/console.log" | cut -c1-400
echo "--- EasyWeld and errors in the game log"
grep -hE "\[EasyWeld\]|Exception" "$R"/data/Instance/*.log 2> /dev/null | sed -E 's/^[-0-9 :.]+ - Thread: +[0-9]+ -> +//' | cut -c1-300 | sort | uniq -c | head -50
echo "--- errors in the Magnetar log"
grep -A3 "\[ERROR\]" "$M/info.log" 2> /dev/null | cut -c1-300 | head -30
echo "--- end of the console"
tail -5 "$R/console.log" | cut -c1-250
[ -z "$end" ] || { echo "FAILED: $end"; exit 1; }
grep -qE "LIVETEST DONE passed [0-9]+ failed 0" "$R/console.log" || { echo "FAILED: see the lines with LIVETEST FAIL"; exit 1; }
