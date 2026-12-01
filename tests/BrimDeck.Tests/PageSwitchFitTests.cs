using BrimDeck.Core;

internal static class PageSwitchFitTests
{
    internal static void Run(Action<string, bool> check)
    {
        // The panel's sizes: 28 DIP buttons, a 40 DIP more button, 4 DIP of padding.
        static int Direct(int pages, double room) => PageSwitchFit.Direct(pages, room, 28, 40, 4);
        static double Width(int direct, bool more) => PageSwitchFit.Width(direct, more, 28, 40, 4);

        check("Seven pages are 206 DIP wide without the more button", Width(7, false) == 206);
        check("Four pages and the more button are 160 DIP wide", Width(4, true) == 160);
        check("Only the more button is 44 DIP wide", Width(0, true) == 44);
        check("Every page stands in the switch while all fit", Direct(7, 206) == 7 && Direct(3, 500) == 3);
        check("One DIP short of all pages, the last ones move to the more button", Direct(7, 205) == 5);
        // The narrowest panel (440 DIP) with a 30 DIP clock, an 8 DIP gap and a 20 DIP inset leaves 177 DIP.
        check("The narrowest panel shows four of seven pages and the more button", Direct(7, 177) == 4 && Width(4, true) <= 177);
        check("Twenty pages on the widest panel still leave the clock its room", Width(Direct(20, 537), true) <= 537 && Direct(20, 537) == 17);
        check("A room too small for one button keeps only the more button", Direct(7, 60) == 0);
        check("No pages need no buttons", Direct(0, 300) == 0);

        // Buttons narrow, to 24 DIP at the least, before a page goes to the more button.
        static double Each(int pages, double room) => PageSwitchFit.ButtonWidth(pages, room, 28, 24, 4);
        static int Shown(int pages, double room) => PageSwitchFit.Direct(pages, room, Each(pages, room), 40, 4);
        check("Buttons keep 28 DIP while every page fits", Each(8, 235) == 28 && Each(7, 206) == 28 && Each(0, 10) == 28);
        // A 520 DIP panel with a 30 DIP clock leaves 217 DIP: seven pages stood there before the weather page came, and so do eight.
        check("Eight pages stand where seven stood, with narrower buttons", Each(8, 217) == 25 && Shown(8, 217) == 8 && Each(8, 206) == 24 && Shown(8, 206) == 8);
        check("The narrowed buttons fit the room", PageSwitchFit.Width(8, false, Each(8, 217), 40, 4) <= 217 && PageSwitchFit.Width(8, false, Each(8, 203), 40, 4) <= 203);
        check("Eight pages at 24 DIP need 203 DIP", Each(8, 203) == 24 && Shown(8, 203) == 8);
        check("One DIP short of that, the buttons keep 28 DIP and the more button takes the rest", Each(8, 202) == 28 && Shown(8, 202) == 5);
        // A 460 DIP panel leaves 187 DIP: too little for eight pages at 24 DIP, as it was for seven at 28.
        check("A 460 DIP panel shows four of eight pages and the more button", Each(8, 187) == 28 && Shown(8, 187) == 4 && Direct(7, 187) == 4);
        check("One DIP short of seven pages, they narrow by one DIP", Each(7, 205) == 27 && Shown(7, 205) == 7);
    }
}
