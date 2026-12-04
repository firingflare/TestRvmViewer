namespace RvmViewer.Wpf.ViewModels
{
    public sealed class PropertyItem
    {
        public PropertyItem(string category, string name, string value)
        {
            Category = category;
            Name = name;
            Value = value;
        }

        public string Category { get; }
        public string Name { get; }
        public string Value { get; }
    }

    public sealed class EncodingOption
    {
        public EncodingOption(string name, string code)
        {
            Name = name;
            Code = code;
        }

        public string Name { get; }
        public string Code { get; }
    }

    public sealed class QualityOption
    {
        public QualityOption(string name, float toleranceRatio)
        {
            Name = name;
            ToleranceRatio = toleranceRatio;
        }

        public string Name { get; }
        public float ToleranceRatio { get; }
    }
}
