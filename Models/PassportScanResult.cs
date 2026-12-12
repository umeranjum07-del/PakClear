namespace PakClear.Models
{
    public class PassportScanResult
    {
        public string FullName { get; set; } = string.Empty;
        public string PassportNumber { get; set; } = string.Empty;
        public string Nationality { get; set; } = string.Empty;
        public string DateOfBirth { get; set; } = string.Empty;
        public string ExpiryDate { get; set; } = string.Empty;
        public string MrzLine1 { get; set; } = string.Empty;
        public string MrzLine2 { get; set; } = string.Empty;
        public bool IsMrzValid { get; set; }
        public string? ValidationError { get; set; }
        public byte[]? PhotoJpeg { get; set; }
        public float[]? Embedding { get; set; }
    }
}
