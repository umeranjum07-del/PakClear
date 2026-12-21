using System;
using PakClear.Services;
using PakClear.Services.Biometrics;

namespace PakClear.Tests;

public class FaceBiometricServiceTests
{
    private readonly FaceBiometricService _service = new();

    private static float[] MakeVector(int length = 128, float fill = 0f)
    {
        var v = new float[length];
        Array.Fill(v, fill);
        return v;
    }

    [Fact]
    public void Compare_IdenticalVectors_ReturnsZeroDistanceAndMatch()
    {
        // Arrange
        float[] a = _service.GenerateEmbedding("UMER_REF", noiseFactor: 0.0);
        float[] b = (float[])a.Clone();

        // Act
        MatchResult result = _service.Compare(a, b);

        // Assert
        Assert.Equal(0.0, result.Distance, precision: 10);
        Assert.Equal(1.0, result.Cosine, precision: 6);
        Assert.Equal(1.0, result.CenteredCosine, precision: 6);
        Assert.True(result.IsMatch);
    }

    [Fact]
    public void Compare_DistanceExactlyAtThreshold_IsMatchTrue()
    {
        // Arrange: 0.5f is exact in IEEE-754 binary floating point (2^-1)
        float[] a = MakeVector();
        float[] b = MakeVector();
        b[0] = (float)AppSettings.MatchDistanceThreshold;

        // Act
        MatchResult result = _service.Compare(a, b);

        // Assert
        Assert.Equal(0.5, result.Distance, precision: 12);
        Assert.True(result.IsMatch);
    }

    [Fact]
    public void Compare_DistanceJustBelowThreshold_IsMatchTrue()
    {
        // Arrange
        float[] a = MakeVector();
        float[] b = MakeVector();
        b[0] = 0.4999f;

        // Act
        MatchResult result = _service.Compare(a, b);

        // Assert
        Assert.True(result.Distance < AppSettings.MatchDistanceThreshold);
        Assert.True(result.IsMatch);
    }

    [Fact]
    public void Compare_DistanceJustAboveThreshold_IsMatchFalse()
    {
        // Arrange
        float[] a = MakeVector();
        float[] b = MakeVector();
        b[0] = 0.5001f;

        // Act
        MatchResult result = _service.Compare(a, b);

        // Assert
        Assert.True(result.Distance > AppSettings.MatchDistanceThreshold);
        Assert.False(result.IsMatch);
    }

    [Fact]
    public void ComputeCosineSimilarity_IdenticalVectors_ReturnsOne()
    {
        // Arrange
        float[] a = MakeVector(fill: 0.25f);
        float[] b = MakeVector(fill: 0.25f);

        // Act
        double cosine = _service.ComputeCosineSimilarity(a, b);

        // Assert
        Assert.Equal(1.0, cosine, precision: 10);
    }

    [Fact]
    public void ComputeCosineSimilarity_OrthogonalVectors_ReturnsZero()
    {
        // Arrange
        float[] a = MakeVector();
        float[] b = MakeVector();
        a[0] = 1f;
        b[1] = 1f;

        // Act
        double cosine = _service.ComputeCosineSimilarity(a, b);

        // Assert
        Assert.Equal(0.0, cosine, precision: 10);
    }

    [Fact]
    public void ComputeCosineSimilarity_ZeroVector_ReturnsZero()
    {
        // Arrange
        float[] a = MakeVector();
        float[] b = MakeVector(fill: 1f);

        // Act
        double cosine = _service.ComputeCosineSimilarity(a, b);

        // Assert
        Assert.Equal(0.0, cosine);
    }

    [Fact]
    public void Compare_EmptyVectors_ThrowsArgumentException()
    {
        // Arrange
        float[] empty = Array.Empty<float>();
        float[] valid = MakeVector();

        // Act & Assert
        Assert.Throws<ArgumentException>(() => _service.Compare(empty, valid));
        Assert.Throws<ArgumentException>(() => _service.Compare(valid, empty));
    }

    [Fact]
    public void Compare_NullVectors_ThrowsArgumentException()
    {
        // Arrange
        float[] valid = MakeVector();

        // Act & Assert
        Assert.Throws<ArgumentException>(() => _service.Compare(null!, valid));
        Assert.Throws<ArgumentException>(() => _service.Compare(valid, null!));
        Assert.Throws<ArgumentException>(() => _service.EuclideanDistance(null!, valid));
        Assert.Throws<ArgumentException>(() => _service.ComputeCosineSimilarity(valid, null!));
    }

    [Fact]
    public void Compare_MismatchedVectorLengths_CurrentlyTruncatesToShorter()
    {
        // Arrange: FaceBiometricService uses Math.Min(a.Length, b.Length) without throwing.
        float[] shorter = MakeVector(length: 64, fill: 1f);
        float[] longer = MakeVector(length: 128, fill: 1f);
        longer[100] = 99f; // ignored because len = 64

        // Act
        MatchResult result = _service.Compare(shorter, longer);

        // Assert: Documents current behavior (silently truncates to min length).
        Assert.Equal(0.0, result.Distance, precision: 10);
        Assert.True(result.IsMatch);
    }

    [Fact]
    public void VerifyFaceMatch_ReturnsExpectedRoundedFields()
    {
        // Arrange
        float[] a = MakeVector();
        float[] b = MakeVector();
        b[0] = 0.40f;

        // Act
        BiometricVerificationResult res = _service.VerifyFaceMatch(a, b, simulateBlink: true);

        // Assert
        Assert.True(res.IsMatch);
        Assert.Equal(0.4, res.Distance, precision: 4);
        Assert.Equal(AppSettings.MatchDistanceThreshold, res.Threshold);
        Assert.True(res.LivenessPassed);
        Assert.True(res.BlinkDetected);
        Assert.Equal("High Confidence Match", res.QualityAssessment);
    }
}
