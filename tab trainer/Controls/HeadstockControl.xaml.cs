using System.Windows.Controls;

namespace tab_trainer.Controls
{
    /// <summary>
    /// Displays a fixed six-string guitar headstock.
    ///
    /// This control owns only the visual representation
    /// and, in later milestones, string selection.
    /// It does not own tuning or pitch-detection logic.
    /// </summary>
    public partial class HeadstockControl : UserControl
    {
        public HeadstockControl()
        {
            InitializeComponent();
        }
    }
}