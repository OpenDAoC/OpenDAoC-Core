import { httpPost } from "../../http/http";
import { Sequence } from "../macros";

export interface CreateSequenceResponse {
  success?: boolean;
  objectId?: string;
  error?: string;
}

export const createSequence = async (
  currentSequence: Sequence,
): Promise<CreateSequenceResponse> => {
  return (await httpPost(
    `macros/create`,
    currentSequence,
  )) as CreateSequenceResponse;
};

export interface DeleteSequenceResponse {
  success?: boolean;
  error?: string;
}

export const deleteSequence = async (
  objectId: string,
): Promise<DeleteSequenceResponse> => {
  return (await httpPost(`macros/delete`, {
    objectId,
  })) as DeleteSequenceResponse;
};
