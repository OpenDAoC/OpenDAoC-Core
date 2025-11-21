import React from "react";
import { useRouteError } from "react-router-dom";
import { errorReportingService } from "../services/errorReportingService";

const RouterErrorBoundary: React.FC = () => {
  const error = useRouteError() as any;

  React.useEffect(() => {
    if (error) {
      errorReportingService.reportRouterError(error);
    }
  }, [error]);

  return null;
};

export default RouterErrorBoundary;
