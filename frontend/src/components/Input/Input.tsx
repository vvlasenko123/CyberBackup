import React, { useId } from 'react';
import './Input.css';

interface InputProps {
  label: string;
  type?: string;
  placeholder?: string;
  value: string;
  onChange: (value: string) => void;
  error?: string;
}

export const Input: React.FC<InputProps> = ({
  label,
  type = 'text',
  placeholder,
  value,
  onChange,
  error,
}) => {
  const id = useId();
  const errorId = `${id}-error`;
  return (
    <div className="input-group">
      <label className="input-label" htmlFor={id}>{label}</label>
      <input
        id={id}
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? errorId : undefined}
        type={type}
        placeholder={placeholder}
        value={value}
        onChange={(e) => onChange(e.target.value)}
        className={`input-field ${error ? 'error' : ''}`}
      />
      {error && <div className="input-error" id={errorId}>{error}</div>}
    </div>
  );
};