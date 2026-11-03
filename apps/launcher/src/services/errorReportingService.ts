import * as Sentry from "@sentry/react";
import { httpPost, isTauri } from "../http/http";
import { getVersion } from "../runtime";
import { error as tauriLogError } from "../runtime/log";

interface ErrorReport {
  message: string;
  callstack: string;
  page: string;
  tauriVersion: string;
  timestamp: string;
}

class ErrorReportingService {
  constructor() {
    this.setupGlobalErrorHandlers();
  }

  private setupGlobalErrorHandlers() {
    // Handle unhandled promise rejections
    window.addEventListener("unhandledrejection", (event) => {
      this.reportError(
        `Unhandled Promise Rejection: ${event.reason?.message || event.reason}`,
        event.reason?.stack || "No stack trace available",
      );
    });

    // Handle other JavaScript errors
    window.addEventListener("error", (event) => {
      this.reportError(
        event.message,
        event.error?.stack || "No stack trace available",
      );
    });
  }

  async reportError(message: string, callstack: string): Promise<void> {
    try {
      if (isTauri) {
        const tauriVersion = await getVersion();

        const errorReport: ErrorReport = {
          message,
          callstack,
          page: window.location.pathname,
          tauriVersion,
          timestamp: new Date().toISOString(),
        };
        void tauriLogError(
          `[FrontendError] ${JSON.stringify(errorReport)}`,
        ).catch(() => undefined);
        await httpPost(`launchererrors/report`, errorReport);
      }
    } catch (reportingError) {
      console.error("Failed to send error report:", reportingError);
      if (isTauri) {
        void tauriLogError(
          `[FrontendError] Failed to send error report: ${
            reportingError instanceof Error
              ? reportingError.message
              : String(reportingError)
          }`,
        ).catch(() => undefined);
      }
    }
  }

  // Method for React Error Boundary to use
  reportReactError(error: Error, errorInfo: { componentStack: string }): void {
    const callstack =
      error.stack || errorInfo.componentStack || "No stack trace available";
    Sentry.captureReactException(error, errorInfo);
    this.reportError(error.message, callstack);
  }

  // Method for Router Error Boundary to use
  reportRouterError(error: any): void {
    const message = error.message || "Router error";
    const callstack = error.stack || "No stack trace available";
    Sentry.captureException(error);
    this.reportError(message, callstack);
  }
}

export const errorReportingService = new ErrorReportingService();
