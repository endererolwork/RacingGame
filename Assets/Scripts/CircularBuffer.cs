namespace Race
{
    /// <summary>
    /// Fixed-size ring buffer indexed by tick. Old entries are overwritten.
    /// </summary>
    public class CircularBuffer<T>
    {
        readonly T[] buffer;

        public int Capacity => buffer.Length;

        public CircularBuffer(int capacity)
        {
            buffer = new T[capacity];
        }

        public void Add(T item, int index) => buffer[Wrap(index)] = item;
        public T Get(int index) => buffer[Wrap(index)];
        public void Clear() => System.Array.Clear(buffer, 0, buffer.Length);

        int Wrap(int index)
        {
            int wrapped = index % buffer.Length;
            return wrapped < 0 ? wrapped + buffer.Length : wrapped;
        }
    }
}
