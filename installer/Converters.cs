using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace ChzzkChaosInstaller
{
    /// <summary>값 == 파라미터 → true (라디오 버튼 페이지 전환용). 되돌리면 파라미터.</summary>
    public class EqConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => Equals(v?.ToString(), p?.ToString());
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => v is bool b && b ? p : Binding.DoNothing;
    }

    /// <summary>값 == 파라미터 → Visible.</summary>
    public class EqVisConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => Equals(v?.ToString(), p?.ToString()) ? Visibility.Visible : Visibility.Collapsed;
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    /// <summary>bool → Visible. 파라미터 "not" 이면 반대.</summary>
    public class BoolVisConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c)
        {
            bool b = v is bool x && x;
            if ((p as string) == "not") b = !b;
            return b ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    /// <summary>null/빈 문자열 → Collapsed. 파라미터 "not" 이면 반대.</summary>
    public class EmptyVisConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c)
        {
            bool has = v != null && !(v is string s && s.Length == 0);
            if ((p as string) == "not") has = !has;
            return has ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    public class NotConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => !(v is bool b && b);
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => !(v is bool b && b);
    }

    /// <summary>[글자, 펼침] → 글자가 있고 접혀 있을 때만 보인다.</summary>
    public class HintVisConverter : IMultiValueConverter
    {
        public object Convert(object[] v, Type t, object p, CultureInfo c) =>
            v.Length == 2 && v[0] is string s && s.Length > 0 && !(v[1] is bool b && b) ? Visibility.Visible : Visibility.Collapsed;
        public object[] ConvertBack(object v, Type[] t, object p, CultureInfo c) => throw new NotSupportedException();
    }
}
