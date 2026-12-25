// <copyright file="Icon.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.Controls
{
    using System;
    using System.Windows;
    using System.Windows.Documents;
    using System.Windows.Media;

    /// <summary>
    /// Outline drawn on a 24x24 grid, with the color of the surrounding text.
    /// </summary>
    public class Icon : FrameworkElement
    {
        public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
            "Data", typeof(Geometry), typeof(Icon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
            typeof(Icon), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

        private const double GridSize = 24;

        public Geometry Data
        {
            get => (Geometry)this.GetValue(Icon.DataProperty);
            set => this.SetValue(Icon.DataProperty, value);
        }

        public Brush Foreground
        {
            get => (Brush)this.GetValue(Icon.ForegroundProperty);
            set => this.SetValue(Icon.ForegroundProperty, value);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            return new Size(Math.Min(20, availableSize.Width), Math.Min(20, availableSize.Height));
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (this.Data == null)
            {
                return;
            }

            double scale = Math.Min(this.RenderSize.Width, this.RenderSize.Height) / Icon.GridSize;
            if (scale <= 0)
            {
                return;
            }

            // The outline has the same thickness for every size of icon.
            Pen pen = new Pen(this.Foreground, 1.5 / scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

            drawingContext.PushTransform(new ScaleTransform(scale, scale));
            drawingContext.DrawGeometry(null, pen, this.Data);
            drawingContext.Pop();
        }
    }
}
