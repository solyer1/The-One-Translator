using System.Windows;

namespace TheOneTranslator.Views.Dialogs
{
    public partial class GuideDialog : Window
    {
        public GuideDialog()
        {
            InitializeComponent();
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
