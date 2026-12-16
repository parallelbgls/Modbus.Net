namespace ModbusTool.Shared.Models
{

    public class MessageCounter
    {
        private int _sent;
        private int _valid;
        private int _invalid;
        private int _errors;

        public int Sent => _sent;
        public int Valid => _valid;
        public int Invalid => _invalid;
        public int Errors => _errors;

        public void IncrementSent()
        {
            Interlocked.Increment(ref _sent);
        }

        public void IncrementValid()
        {
            Interlocked.Increment(ref _valid);
        }

        public void IncrementInvalid()
        {
            Interlocked.Increment(ref _invalid);
        }

        public void IncrementErrors()
        {
            Interlocked.Increment(ref _errors);
        }

        public void Reset()
        {
            Interlocked.Exchange(ref _sent, 0);
            Interlocked.Exchange(ref _valid, 0);
            Interlocked.Exchange(ref _invalid, 0);
            Interlocked.Exchange(ref _errors, 0);
        }
    }
}
