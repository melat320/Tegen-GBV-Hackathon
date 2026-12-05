using Tegen.Core.Services;

namespace Tegen.Tests;

public class CalculatorEngineTests
{
    [Fact]
    public void StandardArithmetic_ComputesExpectedResults()
    {
        var calc = new CalculatorEngine();

        calc.InputDigit('2');
        calc.InputDigit('5');
        calc.SetOperator(CalculatorOperator.Add);
        calc.InputDigit('1');
        calc.InputDigit('7');
        calc.Evaluate();

        Assert.Equal("42", calc.DisplayText);
        Assert.False(calc.CanEvaluateAsPin);
    }

    [Fact]
    public void ChainedOperatorsAndDecimals_WorkProperly()
    {
        var calc = new CalculatorEngine();

        calc.InputDigit('5');
        calc.InputDecimal();
        calc.InputDigit('5');
        calc.SetOperator(CalculatorOperator.Multiply);
        calc.InputDigit('2');
        calc.SetOperator(CalculatorOperator.Subtract);
        calc.InputDigit('3');
        calc.Evaluate();

        Assert.Equal("8", calc.DisplayText);
    }

    [Fact]
    public void DivideByZero_ShowsErrorAndRecoversOnNextDigit()
    {
        var calc = new CalculatorEngine();

        calc.InputDigit('9');
        calc.SetOperator(CalculatorOperator.Divide);
        calc.InputDigit('0');
        calc.Evaluate();

        Assert.Equal("Error", calc.DisplayText);
        Assert.False(calc.CanEvaluateAsPin);

        calc.InputDigit('7');
        Assert.Equal("7", calc.DisplayText);
        Assert.True(calc.CanEvaluateAsPin);
        Assert.Equal("7", calc.PinCandidate);
    }

    [Fact]
    public void LeadingZeroPin_PreservesRawPinWhileDisplayingNormalNumber()
    {
        var calc = new CalculatorEngine();

        calc.InputDigit('0');
        calc.InputDigit('4');
        calc.InputDigit('2');
        calc.InputDigit('0');

        Assert.Equal("420", calc.DisplayText);
        Assert.True(calc.CanEvaluateAsPin);
        Assert.Equal("0420", calc.PinCandidate);
    }

    [Fact]
    public void AllZeroPin_PreservesPinSequence()
    {
        var calc = new CalculatorEngine();

        calc.InputDigit('0');
        calc.InputDigit('0');
        calc.InputDigit('0');
        calc.InputDigit('0');

        Assert.Equal("0", calc.DisplayText);
        Assert.True(calc.CanEvaluateAsPin);
        Assert.Equal("0000", calc.PinCandidate);
    }

    [Fact]
    public void Backspace_UpdatesBothDisplayAndPinCandidate()
    {
        var calc = new CalculatorEngine();

        calc.InputDigit('0');
        calc.InputDigit('9');
        calc.InputDigit('1');
        calc.InputDigit('9');
        calc.Backspace();
        calc.InputDigit('1');

        Assert.Equal("911", calc.DisplayText);
        Assert.Equal("0911", calc.PinCandidate);
    }

    [Fact]
    public void DecimalOrOperator_InvalidatesPinEvaluation()
    {
        var calc = new CalculatorEngine();
        calc.InputDigit('1');
        calc.InputDigit('2');
        calc.InputDecimal();
        calc.InputDigit('3');

        Assert.False(calc.CanEvaluateAsPin);
        Assert.Equal(string.Empty, calc.PinCandidate);

        calc.ClearAll();
        calc.InputDigit('1');
        calc.InputDigit('2');
        calc.ToggleSign();
        Assert.False(calc.CanEvaluateAsPin);
    }

    [Fact]
    public void PercentOperator_ComputesPercentage()
    {
        var calc = new CalculatorEngine();
        calc.InputDigit('2');
        calc.InputDigit('0');
        calc.InputDigit('0');
        calc.SetOperator(CalculatorOperator.Add);
        calc.InputDigit('1');
        calc.InputDigit('0');
        calc.ApplyPercent();
        calc.Evaluate();

        Assert.Equal("220", calc.DisplayText);
    }
}
