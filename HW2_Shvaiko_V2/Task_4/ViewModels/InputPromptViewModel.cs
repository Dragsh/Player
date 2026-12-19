using System;
using System.Windows.Input;

namespace Task_4.ViewModels
{
    /// <summary>
    /// ViewModel универсального компактного диалога текстового ввода с живой валидацией.
    /// </summary>
    public sealed class InputPromptViewModel : ViewModelBase
    {
        private readonly Func<string, string> _validator;
        private string _inputText;
        private string _validationMessage = string.Empty;

        public InputPromptViewModel(
            string dialogTitle,
            string promptText,
            string initialValue = "",
            Func<string, string> validator = null)
        {
            DialogTitle = string.IsNullOrWhiteSpace(dialogTitle) ? "Ввод значения" : dialogTitle.Trim();
            PromptText = promptText ?? string.Empty;
            _inputText = initialValue ?? string.Empty;
            _validator = validator;

            ConfirmCommand = new RelayCommand(ExecuteConfirm, () => CanConfirm);
            CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(this, false));

            Validate();
        }

        public event EventHandler<bool> CloseRequested;

        public string DialogTitle { get; }

        public string PromptText { get; }

        public string InputText
        {
            get => _inputText;
            set
            {
                if (SetProperty(ref _inputText, value ?? string.Empty))
                    Validate();
            }
        }

        public string ValidationMessage
        {
            get => _validationMessage;
            private set
            {
                if (SetProperty(ref _validationMessage, value ?? string.Empty))
                {
                    OnPropertyChanged(nameof(HasValidationError));
                    OnPropertyChanged(nameof(CanConfirm));
                    (ConfirmCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public bool HasValidationError => !string.IsNullOrWhiteSpace(_validationMessage);

        public bool CanConfirm => !HasValidationError;

        public ICommand ConfirmCommand { get; }

        public ICommand CancelCommand { get; }

        public string Result { get; private set; }

        private void Validate()
        {
            string trimmed = (_inputText ?? string.Empty).Trim();
            ValidationMessage = _validator != null ? (_validator(trimmed) ?? string.Empty) : string.Empty;
        }

        private void ExecuteConfirm()
        {
            Validate();
            if (!CanConfirm)
                return;

            Result = (_inputText ?? string.Empty).Trim();
            CloseRequested?.Invoke(this, true);
        }
    }
}
