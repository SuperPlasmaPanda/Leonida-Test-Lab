# real.sh <W> <H> <fullscreen 0|1> [seconds]: the test game on the real desktop (X11 :0, or WAY=wayland), its frame times
K=$HOME/ltl-3.0-lab/crosscard; T=${4:-13}; c=$(mktemp -d)
python3 $K/ft.py 4 $((T-6)) &
SDL_VIDEO_DRIVER=${WAY:-x11} VK_ADD_LAYER_PATH=$HOME/ltl-3.0/app/linux VK_INSTANCE_LAYERS=VK_LAYER_LTL_timer VK_LOADER_DRIVERS_SELECT='nvidia*' TESTGAME_WIDTH=$1 TESTGAME_HEIGHT=$2 TESTGAME_FULLSCREEN=$3 TESTGAME_PASSES=1 TESTGAME_AUTOSTART=1 TESTGAME_COMPILE_S=1 TESTGAME_CACHE_DIR=$c TESTGAME_LOAD_MB=300 SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT=0x0000/0x0001 gnutimeout $T $K/g/testgame run $c --execute > $K/last.txt 2>&1; wait; rm -r "$c"
