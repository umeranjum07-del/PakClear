using System;
using System.IO;
using Emgu.CV;
using PakClear.Models;
using PakClear.Services;
using PakClear.Services.Biometrics;
using PakClear.Services.Ocr;
using Xunit;

namespace PakClear.Tests;

[Trait("Category", "Integration")]
public class PassportAnalyzerIntegrationTests
{
    private const string TestImagesDir = @"D:\test";

    private static bool AssetsAndImagesExist(params string[] fileNames)
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string modelsDir = Path.Combine(baseDir, "Assets", "Models");
        string tessDir = Path.Combine(baseDir, "Assets", "TessData");
        if (!Directory.Exists(modelsDir) || !Directory.Exists(tessDir))
            return false;

        foreach (var f in fileNames)
        {
            if (!File.Exists(Path.Combine(TestImagesDir, f)))
                return false;
        }
        return true;
    }

    [Fact]
    public void Analyze_PassportCleared_ValidWithEmbedding()
    {
        if (!AssetsAndImagesExist("passport_cleared.jpg"))
            return;

        using var img = CvInvoke.Imread(Path.Combine(TestImagesDir, "passport_cleared.jpg"));
        var res = PassportAnalyzer.Analyze(img);

        Assert.NotNull(res);
        Assert.True(res!.IsMrzValid, res.ValidationError);
        Assert.Equal("PK2048593", res.PassportNumber);
        Assert.NotNull(res.PhotoJpeg);
        Assert.True(res.PhotoJpeg!.Length > 0);
        Assert.NotNull(res.Embedding);
        Assert.Equal(128, res.Embedding!.Length);
    }

    [Fact]
    public void Analyze_PassportBadChecksum_InvalidWithChecksumMessage()
    {
        if (!AssetsAndImagesExist("passport_bad_checksum.jpg"))
            return;

        using var img = CvInvoke.Imread(Path.Combine(TestImagesDir, "passport_bad_checksum.jpg"));
        var res = PassportAnalyzer.Analyze(img);

        Assert.NotNull(res);
        Assert.False(res!.IsMrzValid);
        Assert.NotNull(res.ValidationError);
        Assert.Contains("check", res.ValidationError!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Analyze_PassportExpired_InvalidWithExpiredMessage()
    {
        if (!AssetsAndImagesExist("passport_expired.jpg"))
            return;

        using var img = CvInvoke.Imread(Path.Combine(TestImagesDir, "passport_expired.jpg"));
        var res = PassportAnalyzer.Analyze(img);

        Assert.NotNull(res);
        Assert.False(res!.IsMrzValid);
        Assert.NotNull(res.ValidationError);
        Assert.Contains("expired", res.ValidationError!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Analyze_PassportEclHit_ValidWithNumber()
    {
        if (!AssetsAndImagesExist("passport_ecl_hit.jpg"))
            return;

        using var img = CvInvoke.Imread(Path.Combine(TestImagesDir, "passport_ecl_hit.jpg"));
        var res = PassportAnalyzer.Analyze(img);

        Assert.NotNull(res);
        Assert.True(res!.IsMrzValid, res.ValidationError);
        Assert.Equal("PK9918234", res.PassportNumber);
    }

    [Fact]
    public void FaceDistance_SamePersonAndDifferentPerson_MeetThreshold()
    {
        if (!AssetsAndImagesExist("me1.jpg", "me2.jpeg", "other.jpeg"))
            return;

        var bio = new FaceBiometricService();
        using var me1 = CvInvoke.Imread(Path.Combine(TestImagesDir, "me1.jpg"));
        using var me2 = CvInvoke.Imread(Path.Combine(TestImagesDir, "me2.jpeg"));
        using var other = CvInvoke.Imread(Path.Combine(TestImagesDir, "other.jpeg"));

        var e1 = bio.GetEmbedding(me1);
        var e2 = bio.GetEmbedding(me2);
        var eOther = bio.GetEmbedding(other);

        Assert.NotNull(e1);
        Assert.NotNull(e2);
        Assert.NotNull(eOther);

        double sameDist = bio.Compare(e1!, e2!).Distance;
        double diffDist = bio.Compare(e1!, eOther!).Distance;

        Assert.True(sameDist <= AppSettings.MatchDistanceThreshold, $"Expected sameDist <= {AppSettings.MatchDistanceThreshold}, got {sameDist}");
        Assert.True(diffDist > AppSettings.MatchDistanceThreshold, $"Expected diffDist > {AppSettings.MatchDistanceThreshold}, got {diffDist}");
    }
}
