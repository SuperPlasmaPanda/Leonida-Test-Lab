# What each part kept built in app/linux is made of. build.sh notes the sources it built from in built-from.txt, and build-linux.sh
# packs only parts whose sources are still those: an old part ships old faults, or numbers that do not compare. (Not by the
# age of their commits: a source can change without a change to what is built, such as in its tests.) Run from the repository's folder.
# (The camera flight, libltl-flight.so, is not kept built: flight.sh builds it when it is needed.)
parts="libltl-timer.so libltl-cardtimer.so ltl-recorder"
made_of() {
    case $1 in
        libltl-timer.so) set -- timer/linux/ltl-timer.c ;;
        libltl-cardtimer.so) set -- timer/linux/ltl-cardtimer.cpp ;;
        ltl-recorder) set -- timer/linux/ltl-recorder.c ;;
    esac
    find "$@" timer/linux/build.sh -type f | LC_ALL=C sort | xargs sha256sum | sha256sum | cut -c1-64
}
# A built part must load on older systems too: it may ask for no newer C library than 2.34 (Ubuntu 22.04, SteamOS 3.5, Debian 12), and for no C++ library.
fits_older_systems() {
    newest=$(objdump -T "$1" | grep -o 'GLIBC_[0-9.]*' | sort -Vu | tail -1)
    if objdump -p "$1" | grep -q 'NEEDED.*libstdc++'; then echo "$1 asks the system for its C++ library: it has to be in the file"; return 1; fi
    echo "$1 needs $newest"; [ "$(printf '%s\nGLIBC_2.34\n' "$newest" | sort -V | tail -1)" = GLIBC_2.34 ] || { echo "too new a C library is asked for"; return 1; }
}
# "sh timer/linux/parts.sh check": says which part is behind its source, and fails. (build-linux.sh asks the same before it packs.)
if [ "$1" = check ]; then
    behind=0
    for f in $parts; do grep -qx "$f $(made_of $f)" timer/linux/built-from.txt || { echo "BEHIND: app/linux/$f was built from another version of its source. Only the built file is old, the code may be fine: timer/linux/build.sh builds it again"; behind=1; }; done
    sha256sum -c --quiet timer/linux/ffmpeg-built-from.txt || { echo "BEHIND: app/linux/ffmpeg and ffprobe are not what timer/linux/ffmpeg.sh, as it is now, made: run it again"; behind=1; }
    for f in timer/linux/VkLayer_LTL_*.json; do cmp -s "$f" "app/linux/${f##*/}" || { echo "BEHIND: app/linux/${f##*/} is not the one in timer/linux: timer/linux/build.sh copies it"; behind=1; }; done
    [ $behind = 0 ] && echo "all built parts are from today's source"; exit $behind
fi
