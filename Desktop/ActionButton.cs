using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
#if WINDOWS
using WinButton=Microsoft.UI.Xaml.Controls.Button;
using PointerArgs=Microsoft.UI.Xaml.Input.PointerRoutedEventArgs;
#endif

namespace Shiju;

internal sealed partial class NotebookPage
{
    // All text actions, including transparent links, use the same feedback.
    // Keep the resting colour separate: a click can change the active tab
    // before the pointer has left the button.
    sealed class ActionButton : Button
    {
        static readonly Color lightOver=Color.FromArgb("#D4EBE4"),lightDown=Color.FromArgb("#B7DDCF");
        static readonly Color darkOver=Color.FromArgb("#30504F"),darkDown=Color.FromArgb("#3A6660");
        static readonly Color lightPrimaryOver=Color.FromArgb("#005849"),lightPrimaryDown=Color.FromArgb("#00463A");
        static readonly Color darkPrimaryOver=Color.FromArgb("#9AE7D8"),darkPrimaryDown=Color.FromArgb("#5BBCA9");
        Color rest=Colors.Transparent;
        bool over,down,painting;
        Color Shade(bool press)
        {
            bool dark=Ink.Red>.5;
            if(rest.Equals(Main))return dark?(press?darkPrimaryDown:darkPrimaryOver):(press?lightPrimaryDown:lightPrimaryOver);
            return dark?(press?darkDown:darkOver):(press?lightDown:lightOver);
        }

        public ActionButton()
        {
            Pressed+=(_,_)=>{down=true;Paint();};
            Released+=(_,_)=>{down=false;Paint();};
            Unloaded+=(_,_)=>Point(false);
            PropertyChanged+=(_,e)=>{
                if(painting)return;
                if(e.PropertyName==nameof(IsEnabled)&&!IsEnabled){Point(false);return;}
                if(e.PropertyName==nameof(BackgroundColor))
                {
                    rest=BackgroundColor??Colors.Transparent;
                    if(over||down)Paint();
                }
            };
#if WINDOWS
            HandlerChanged+=(_,_)=>{
                if(Handler?.PlatformView is not WinButton b)return;
                b.BorderThickness=new Microsoft.UI.Xaml.Thickness(0);
                b.PointerEntered+=Enter;b.PointerExited+=Leave;b.PointerCanceled+=Leave;
            };
            HandlerChanging+=(_,e)=>{
                if(e.OldHandler?.PlatformView is not WinButton b)return;
                b.PointerEntered-=Enter;b.PointerExited-=Leave;b.PointerCanceled-=Leave;
            };
#else
            var pointer=new PointerGestureRecognizer();
            pointer.PointerEntered+=(_,_)=>Point(true);
            pointer.PointerExited+=(_,_)=>Point(false);
            GestureRecognizers.Add(pointer);
#endif
        }
        internal void Point(bool inside)
        {
            over=inside&&IsEnabled;
            if(!over)down=false;
            Paint();
        }
        void Paint()
        {
            var next=IsEnabled&&(down||over)?Shade(down):rest;
            if(next.Equals(BackgroundColor))return;
            painting=true;
            try{BackgroundColor=next;}finally{painting=false;}
        }
#if WINDOWS
        void Enter(object sender,PointerArgs args)=>Point(true);
        void Leave(object sender,PointerArgs args)=>Point(false);
#endif
    }
}
