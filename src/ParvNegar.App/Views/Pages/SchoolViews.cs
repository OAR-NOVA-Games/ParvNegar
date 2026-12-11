using System.Windows;
using System.Windows.Controls;
using ParvNegar.App.ViewModels;

namespace ParvNegar.App.Views.Pages
{
    public partial class SchoolYearsView : UserControl
    {
        public SchoolYearsView() { InitializeComponent(); }

        /// <summary>The Owner's password goes straight into one re-authentication call and the box is cleared.</summary>
        private void OnBeginCorrection(object sender, RoutedEventArgs e)
        {
            ((SchoolYearsViewModel)DataContext).BeginCorrection(CorrectionPw.Password);
            PageHelpers.Clear(CorrectionPw);
        }
    }

    public partial class CatalogsView : UserControl { public CatalogsView() { InitializeComponent(); } }
    public partial class StudentsView : UserControl { public StudentsView() { InitializeComponent(); } }
    public partial class PromotionView : UserControl { public PromotionView() { InitializeComponent(); } }
    public partial class StudentRecordView : UserControl { public StudentRecordView() { InitializeComponent(); } }
}
