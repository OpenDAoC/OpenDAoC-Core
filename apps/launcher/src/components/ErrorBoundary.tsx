import { Component, ReactNode } from "react";
import { errorReportingService } from "../services/errorReportingService";

interface ErrorBoundaryState {
  hasError: boolean;
}

interface ErrorBoundaryProps {
  children: ReactNode;
}

class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
  constructor(props: ErrorBoundaryProps) {
    super(props);
    this.state = { hasError: false };
  }

  static getDerivedStateFromError(): ErrorBoundaryState {
    // Update state so the next render will show the children normally
    return { hasError: false }; // Always return false to keep app running
  }

  componentDidCatch(error: Error, errorInfo: { componentStack: string }) {
    // Report error to server
    errorReportingService.reportReactError(error, errorInfo);
  }

  render() {
    // Always render children - never show error UI
    return this.props.children;
  }
}

export default ErrorBoundary;
