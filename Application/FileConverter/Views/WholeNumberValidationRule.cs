// <copyright file="WholeNumberValidationRule.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Views
{
    using System.Globalization;
    using System.Windows.Controls;

    public class WholeNumberValidationRule : ValidationRule
    {
        public int Minimum
        {
            get;
            set;
        }

        public int Maximum
        {
            get;
            set;
        }

        public override ValidationResult Validate(object value, CultureInfo cultureInfo)
        {
            if (int.TryParse(value as string, NumberStyles.None, CultureInfo.InvariantCulture, out int number) &&
                number >= this.Minimum && number <= this.Maximum)
            {
                return ValidationResult.ValidResult;
            }

            return new ValidationResult(false, $"Enter a whole number from {this.Minimum} to {this.Maximum}.");
        }
    }
}
