# all.sh <name>: the same short runs on the real 1440p monitor before and after the switch; result in <name>.txt
K=~/ltl-3.0-lab/crosscard; : > $K/$1.txt
for k in 1 2 3; do for t in 14000000 6000000 20000; do echo "load $t: $(TESTGAME_TURNS=$t sh $K/real.sh 2560 1440 1 13 | grep fps)" | tee -a $K/$1.txt; done; done
