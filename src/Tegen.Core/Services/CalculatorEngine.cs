using System.Globalization;

namespace Tegen.Core.Services;

public enum CalculatorOperator
{
    None,
    Add,
    Subtract,
    Multiply,
    Divide
}

/// <summary>
/// Pure calculator state machine with hidden pure-digit sequence tracking for vault PIN verification.
/// </summary>
public sealed class CalculatorEngine
{
    private const int MaxDisplayDigits = 15;

    private string _currentInput = "0";
    private string _rawPinDigits = string.Empty;
    private double? _accumulator;
    private CalculatorOperator _pendingOperator = CalculatorOperator.None;
    private bool _justEvaluated;
    private bool _awaitingSecondOperand;
    private bool _isError;
    private bool _pinBufferInvalidated;

    public string DisplayText => _isError ? "Error" : _currentInput;
    public string ExpressionText { get; private set; } = string.Empty;

    /// <summary>
    /// True only when the user has entered a clean sequence of digits since last AC / '=' with no operators, decimals, or sign toggles.
    /// </summary>
    public bool CanEvaluateAsPin =>
        !_isError &&
        !_pinBufferInvalidated &&
        _pendingOperator == CalculatorOperator.None &&
        _accumulator is null &&
        !_awaitingSecondOperand &&
        _rawPinDigits.Length > 0;

    public string PinCandidate => CanEvaluateAsPin ? _rawPinDigits : string.Empty;

    public void InputDigit(char digit)
    {
        if (digit < '0' || digit > '9')
            throw new ArgumentOutOfRangeException(nameof(digit));

        if (_isError || _justEvaluated)
        {
            ClearAll();
        }

        if (_awaitingSecondOperand)
        {
            _currentInput = digit.ToString();
            _awaitingSecondOperand = false;
            _pinBufferInvalidated = true;
            return;
        }

        if (!_pinBufferInvalidated && !_currentInput.Contains('.'))
        {
            if (_rawPinDigits.Length < MaxDisplayDigits)
                _rawPinDigits += digit;
        }

        string digitCountSource = _currentInput.Replace("-", string.Empty).Replace(".", string.Empty);
        if (digitCountSource.Length >= MaxDisplayDigits)
            return;

        if (_currentInput == "0")
            _currentInput = digit.ToString();
        else if (_currentInput == "-0")
            _currentInput = "-" + digit;
        else
            _currentInput += digit;
    }

    public void InputDecimal()
    {
        if (_isError || _justEvaluated)
            ClearAll();

        _pinBufferInvalidated = true;

        if (_awaitingSecondOperand)
        {
            _currentInput = "0.";
            _awaitingSecondOperand = false;
            return;
        }

        if (!_currentInput.Contains('.'))
            _currentInput += ".";
    }

    public void ToggleSign()
    {
        if (_isError)
            return;

        _pinBufferInvalidated = true;
        _justEvaluated = false;

        if (_currentInput == "0")
            return;

        _currentInput = _currentInput.StartsWith('-')
            ? _currentInput[1..]
            : "-" + _currentInput;
    }

    public void ApplyPercent()
    {
        if (_isError)
            return;

        _pinBufferInvalidated = true;

        if (!TryParseCurrent(out double current))
            return;

        double value = _accumulator.HasValue && _pendingOperator is CalculatorOperator.Add or CalculatorOperator.Subtract
            ? _accumulator.Value * (current / 100.0)
            : current / 100.0;

        _currentInput = FormatNumber(value);
        _awaitingSecondOperand = false;
    }

    public void Backspace()
    {
        if (_isError || _justEvaluated)
        {
            ClearAll();
            return;
        }

        if (_awaitingSecondOperand)
            return;

        if (!_pinBufferInvalidated && _rawPinDigits.Length > 0)
            _rawPinDigits = _rawPinDigits[..^1];

        if (_currentInput.Length <= 1 || (_currentInput.Length == 2 && _currentInput.StartsWith('-')))
        {
            _currentInput = "0";
        }
        else
        {
            _currentInput = _currentInput[..^1];
        }
    }

    public void SetOperator(CalculatorOperator op)
    {
        if (op == CalculatorOperator.None || _isError)
            return;

        _pinBufferInvalidated = true;

        if (!TryParseCurrent(out double current))
            return;

        if (_pendingOperator != CalculatorOperator.None && !_awaitingSecondOperand && !_justEvaluated && _accumulator.HasValue)
        {
            if (!TryCompute(_accumulator.Value, current, _pendingOperator, out double intermediate))
            {
                SetErrorState();
                return;
            }

            _accumulator = intermediate;
            _currentInput = FormatNumber(intermediate);
        }
        else
        {
            _accumulator = current;
        }

        _pendingOperator = op;
        _awaitingSecondOperand = true;
        _justEvaluated = false;
        ExpressionText = $"{FormatNumber(_accumulator.Value)} {OperatorSymbol(op)}";
    }

    public void Evaluate()
    {
        if (_isError)
            return;

        if (_pendingOperator == CalculatorOperator.None || !_accumulator.HasValue)
        {
            _justEvaluated = true;
            _pinBufferInvalidated = true;
            return;
        }

        if (!TryParseCurrent(out double rhs))
            return;

        double lhs = _accumulator.Value;
        CalculatorOperator op = _pendingOperator;

        if (!TryCompute(lhs, rhs, op, out double result))
        {
            SetErrorState();
            return;
        }

        ExpressionText = $"{FormatNumber(lhs)} {OperatorSymbol(op)} {FormatNumber(rhs)} =";
        _currentInput = FormatNumber(result);
        _accumulator = null;
        _pendingOperator = CalculatorOperator.None;
        _awaitingSecondOperand = false;
        _justEvaluated = true;
        _pinBufferInvalidated = true;
        _rawPinDigits = string.Empty;
    }

    public void ClearAll()
    {
        _currentInput = "0";
        _rawPinDigits = string.Empty;
        _accumulator = null;
        _pendingOperator = CalculatorOperator.None;
        _justEvaluated = false;
        _awaitingSecondOperand = false;
        _isError = false;
        _pinBufferInvalidated = false;
        ExpressionText = string.Empty;
    }

    private void SetErrorState()
    {
        _isError = true;
        _currentInput = "Error";
        _rawPinDigits = string.Empty;
        _accumulator = null;
        _pendingOperator = CalculatorOperator.None;
        _awaitingSecondOperand = false;
        _justEvaluated = false;
        _pinBufferInvalidated = true;
        ExpressionText = string.Empty;
    }

    private bool TryParseCurrent(out double value) =>
        double.TryParse(_currentInput, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static bool TryCompute(double lhs, double rhs, CalculatorOperator op, out double result)
    {
        result = op switch
        {
            CalculatorOperator.Add => lhs + rhs,
            CalculatorOperator.Subtract => lhs - rhs,
            CalculatorOperator.Multiply => lhs * rhs,
            CalculatorOperator.Divide => rhs == 0.0 ? double.NaN : lhs / rhs,
            _ => rhs
        };

        return !double.IsNaN(result) && !double.IsInfinity(result);
    }

    private static string OperatorSymbol(CalculatorOperator op) => op switch
    {
        CalculatorOperator.Add => "+",
        CalculatorOperator.Subtract => "-",
        CalculatorOperator.Multiply => "×",
        CalculatorOperator.Divide => "÷",
        _ => string.Empty
    };

    private static string FormatNumber(double value)
    {
        if (Math.Abs(value) < 1e-12)
            value = 0;

        string formatted = value.ToString("G12", CultureInfo.InvariantCulture);
        return formatted == "-0" ? "0" : formatted;
    }
}
