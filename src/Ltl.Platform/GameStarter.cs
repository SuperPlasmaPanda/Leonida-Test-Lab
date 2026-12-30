// Some builds come with a small program that starts the game as a second one (Tequila's tequila.exe starts native\tequila.exe)
// and stays open beside it, even with a window. Which of the two is the game shows in their memory: a game in its world
// keeps many gigabytes, a starter next to nothing.
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    public static class GameStarter
    {
        public const double SmallMb = 1024, GameMb = 1536;   // (a starter stays below the first; a game is above the second long before its world is there)
        // The program that is the game: the biggest of those the starter started that has a window; pid itself when it is no starter.
        public static int Game(int pid, double ownMb, IEnumerable<(int Pid, double Mb, bool Window)> started)
        {
            if (ownMb >= SmallMb) return pid;
            var game = started.Where(p => p.Window && p.Mb >= GameMb).OrderByDescending(p => p.Mb).FirstOrDefault();
            return game.Pid == 0 ? pid : game.Pid;
        }
    }
}
